using System.Net;
using AuthStarter.Api.Common.Cors;
using AuthStarter.Api.Common.Http;
using AuthStarter.Api.Common.Observability;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Cors.Infrastructure;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace AuthStarter.Api.IntegrationTests;

/// <summary>
/// M10 跨切面設定的快速單元測試（無需容器／HTTP）：聚焦三個由設定驅動的擴充其<strong>解析與快速失敗</strong>行為——
/// CORS 來源白名單的正規化／驗證、ForwardedHeaders 信任來源的解析、OpenTelemetry 端點驗證。
/// 安全要點：壞設定要在啟動時就炸（而非悄悄套用無效值）。
/// </summary>
public sealed class CrossCuttingConfigurationTests
{
    private static IConfiguration Config(params (string Key, string? Value)[] pairs) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(pairs.Select(pair => new KeyValuePair<string, string?>(pair.Key, pair.Value)))
            .Build();

    // ── CORS ────────────────────────────────────────────────────────────────

    [Fact]
    public void AddAppCors_NormalizesOrigin_StrippingTrailingSlash()
    {
        var services = new ServiceCollection();
        services.AddAppCors(Config(("Cors:AllowedOrigins:0", "https://app.example.com/")));

        using var provider = services.BuildServiceProvider();
        var policy = provider.GetRequiredService<IOptions<CorsOptions>>().Value
            .GetPolicy(AppCorsServiceCollectionExtensions.PolicyName);

        Assert.NotNull(policy);
        Assert.Contains("https://app.example.com", policy!.Origins);
        // 正規化後不應殘留結尾斜線（CORS 來源僅比對 scheme+host+port）。
        Assert.DoesNotContain("https://app.example.com/", policy.Origins);
    }

    [Fact]
    public void AddAppCors_WithNoOrigins_ProducesEmptyOriginPolicy()
    {
        var services = new ServiceCollection();
        services.AddAppCors(Config());

        using var provider = services.BuildServiceProvider();
        var policy = provider.GetRequiredService<IOptions<CorsOptions>>().Value
            .GetPolicy(AppCorsServiceCollectionExtensions.PolicyName);

        Assert.NotNull(policy);
        // 沒設定來源＝拒絕所有跨來源（空白名單，且絕不 AllowAnyOrigin）。
        Assert.Empty(policy!.Origins);
        Assert.False(policy.AllowAnyOrigin);
    }

    [Theory]
    [InlineData("not-a-url")]
    [InlineData("ftp://app.example.com")]            // 非 http/https
    [InlineData("https://app.example.com/path")]     // 含路徑
    [InlineData("https://app.example.com?q=1")]      // 含 query
    public void AddAppCors_WithInvalidOrigin_FailsFast(string origin)
    {
        var services = new ServiceCollection();

        Assert.Throws<InvalidOperationException>(() =>
            services.AddAppCors(Config(("Cors:AllowedOrigins:0", origin))));
    }

    // ── ForwardedHeaders ─────────────────────────────────────────────────────

    [Fact]
    public void AddAppForwardedHeaders_ParsesTrustedProxiesAndNetworks()
    {
        var services = new ServiceCollection();
        services.AddAppForwardedHeaders(Config(
            ("ForwardedHeaders:KnownProxies:0", "10.0.0.5"),
            ("ForwardedHeaders:KnownNetworks:0", "10.0.0.0/8")));

        using var provider = services.BuildServiceProvider();
        var options = provider.GetRequiredService<IOptions<ForwardedHeadersOptions>>().Value;

        Assert.True(options.ForwardedHeaders.HasFlag(ForwardedHeaders.XForwardedFor));
        Assert.True(options.ForwardedHeaders.HasFlag(ForwardedHeaders.XForwardedProto));
        Assert.Contains(IPAddress.Parse("10.0.0.5"), options.KnownProxies);
        Assert.Contains(options.KnownIPNetworks,
            network => network.BaseAddress.Equals(IPAddress.Parse("10.0.0.0")) && network.PrefixLength == 8);
    }

    [Fact]
    public void AddAppForwardedHeaders_WithInvalidProxyIp_FailsFast()
    {
        var services = new ServiceCollection();
        services.AddAppForwardedHeaders(Config(("ForwardedHeaders:KnownProxies:0", "not-an-ip")));

        using var provider = services.BuildServiceProvider();

        Assert.Throws<InvalidOperationException>(() =>
            _ = provider.GetRequiredService<IOptions<ForwardedHeadersOptions>>().Value);
    }

    [Fact]
    public void AddAppForwardedHeaders_WithBlankEntries_AreIgnored_NotFailFast()
    {
        // 對應 .env.example 留空佔位（KnownProxies__0= / KnownNetworks__0=）的情境：空白項視為未設定而略過，
        // 不應因空字串而啟動失敗（否則複製 .env.example 就無法開機）。
        var services = new ServiceCollection();
        services.AddAppForwardedHeaders(Config(
            ("ForwardedHeaders:KnownProxies:0", ""),
            ("ForwardedHeaders:KnownNetworks:0", "  ")));

        using var provider = services.BuildServiceProvider();
        var options = provider.GetRequiredService<IOptions<ForwardedHeadersOptions>>().Value;

        // 仍套用 X-Forwarded-For/Proto，但不因空白佔位新增任何非法信任來源。
        Assert.True(options.ForwardedHeaders.HasFlag(ForwardedHeaders.XForwardedFor));
        Assert.DoesNotContain(options.KnownIPNetworks, network => network.PrefixLength == 0 && network.BaseAddress.ToString() == "0.0.0.0");
    }

    [Fact]
    public void AddAppForwardedHeaders_WithInvalidNetworkCidr_FailsFast()
    {
        var services = new ServiceCollection();
        services.AddAppForwardedHeaders(Config(("ForwardedHeaders:KnownNetworks:0", "10.0.0.0/999")));

        using var provider = services.BuildServiceProvider();

        Assert.Throws<InvalidOperationException>(() =>
            _ = provider.GetRequiredService<IOptions<ForwardedHeadersOptions>>().Value);
    }

    // ── OpenTelemetry ────────────────────────────────────────────────────────

    [Fact]
    public void AddObservability_WithInvalidOtlpEndpoint_FailsFast()
    {
        var services = new ServiceCollection();

        Assert.Throws<InvalidOperationException>(() =>
            services.AddObservability(Config(("Observability:OtlpEndpoint", "not a uri"))));
    }

    [Fact]
    public void AddObservability_WithNoEndpoint_DoesNotThrow()
    {
        var services = new ServiceCollection();

        // 未設定端點＝只儀器不匯出，註冊不應失敗。
        services.AddObservability(Config());

        using var provider = services.BuildServiceProvider();
        Assert.NotNull(provider);
    }
}
