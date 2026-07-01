using System.Net;
using System.Net.Http.Json;

namespace AuthStarter.Api.IntegrationTests;

/// <summary>
/// M10 跨切面收尾的端到端測試（需經真實 HTTP pipeline）：API 版本化（未支援版本回 400、回報支援版本標頭）與
/// 具名 CORS 原則（允許來源回 <c>Access-Control-Allow-Origin</c>、未允許來源不回）。
/// </summary>
public sealed class CrossCuttingEndToEndTests(CrossCuttingWebAppFactory factory, PostgresContainerFixture db)
    : IClassFixture<CrossCuttingWebAppFactory>, IAsyncLifetime
{
    /// <summary>每個測試前以 Respawn 清空共用容器的資料，確保測試彼此隔離。</summary>
    public ValueTask InitializeAsync() => db.ResetAsync(TestContext.Current.CancellationToken);

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private static object RegisterBody() => new
    {
        email = $"m10-{Guid.NewGuid():N}@example.com",
        password = "Sup3r-Secret-Passw0rd!",
    };

    [Fact]
    public async Task UndefinedApiVersion_IsRejected_NotSilentlyServedAsV1()
    {
        using var client = factory.CreateClient();

        // 以 URL 區段版本化時，未定義的版本路徑（無任何 controller 宣告 2.0）回 404——該版本化資源不存在。
        // 關鍵不變式：v2 絕不被默默當成 v1 服務（否則回 200），故同時確認非 200。
        using var response = await client.PostAsJsonAsync(
            new Uri("/api/v2/auth/register", UriKind.Relative), RegisterBody(), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.NotEqual(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task SupportedVersion_ReportsSupportedVersionsHeader()
    {
        using var client = factory.CreateClient();

        // register 一律回 200（反列舉）；ReportApiVersions 應在回應附上 api-supported-versions 標頭。
        using var response = await client.PostAsJsonAsync(
            new Uri("/api/v1/auth/register", UriKind.Relative), RegisterBody(), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.TryGetValues("api-supported-versions", out var values));
        Assert.Contains(values!, value => value.Contains("1.0", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Cors_AllowedOrigin_IsEchoedInResponse()
    {
        using var client = factory.CreateClient();

        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri("/api/v1/auth/register", UriKind.Relative))
        {
            Content = JsonContent.Create(RegisterBody()),
        };
        request.Headers.Add("Origin", CrossCuttingWebAppFactory.AllowedOrigin);

        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.True(response.Headers.TryGetValues("Access-Control-Allow-Origin", out var allowOrigin));
        Assert.Contains(CrossCuttingWebAppFactory.AllowedOrigin, allowOrigin!);
    }

    [Fact]
    public async Task Cors_DisallowedOrigin_IsNotEchoed()
    {
        using var client = factory.CreateClient();

        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri("/api/v1/auth/register", UriKind.Relative))
        {
            Content = JsonContent.Create(RegisterBody()),
        };
        request.Headers.Add("Origin", "https://evil.example.com");

        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        // 未在白名單內的來源：CORS 中介層不附 Access-Control-Allow-Origin（瀏覽器據此擋下跨來源讀取）。
        Assert.False(response.Headers.Contains("Access-Control-Allow-Origin"));
    }
}
