using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;

namespace AuthStarter.Api.IntegrationTests;

/// <summary>
/// M8d 外部登入（Google OIDC）的端點層級整合測試：聚焦 <strong>config-gating</strong>（未設定 Google client 即 404）與
/// <strong>challenge 導向</strong>（設定後 <c>start</c> 導向 Google 同意畫面），以及未先走 start 直打 callback 的通用 401。
/// 不需真實 Google 憑證——以 dummy client id/secret 即可驗證 scheme 註冊與重導向 URL 的組裝（OAuth 完整往返需真實 IdP）。
/// </summary>
public sealed class GoogleExternalLoginTests(ExternalLoginWebAppFactory factory, PostgresContainerFixture db)
    : IClassFixture<ExternalLoginWebAppFactory>, IAsyncLifetime
{
    /// <summary>每個測試前以 Respawn 清空共用容器的資料，確保測試彼此隔離。</summary>
    public ValueTask InitializeAsync() => db.ResetAsync(TestContext.Current.CancellationToken);

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private static readonly WebApplicationFactoryClientOptions NoRedirect = new() { AllowAutoRedirect = false };

    // 疊加 dummy Google client id/secret（共用同一容器），模擬「已設定」狀態。
    private WebApplicationFactory<Program> EnabledFactory() =>
        factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Authentication:Google:ClientId", "test-client-id.apps.googleusercontent.com");
            builder.UseSetting("Authentication:Google:ClientSecret", "test-client-secret");
        });

    [Fact]
    public async Task Start_WhenGoogleNotConfigured_Returns404()
    {
        using var client = factory.CreateClient(NoRedirect);

        using var response = await client.GetAsync(
            new Uri("/api/v1/auth/external/google/start", UriKind.Relative), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Callback_WhenGoogleNotConfigured_Returns404()
    {
        using var client = factory.CreateClient(NoRedirect);

        using var response = await client.GetAsync(
            new Uri("/api/v1/auth/external/google/callback", UriKind.Relative), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Start_WhenGoogleConfigured_RedirectsToGoogleConsentScreen()
    {
        using var client = EnabledFactory().CreateClient(NoRedirect);

        using var response = await client.GetAsync(
            new Uri("/api/v1/auth/external/google/start", UriKind.Relative), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.NotNull(response.Headers.Location);
        Assert.Equal("accounts.google.com", response.Headers.Location!.Host);
        // 帶上我們設定的 client id，且要求回呼帶回信箱（scope 含 email）。
        Assert.Contains("test-client-id.apps.googleusercontent.com", response.Headers.Location.Query, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Callback_WhenGoogleConfigured_NoExternalCookie_ReturnsGenericUnauthorized()
    {
        // 未先走 start（無進行中的外部登入、無 external cookie）直打 callback → 通用 401（非 500）。
        using var client = EnabledFactory().CreateClient(NoRedirect);

        using var response = await client.GetAsync(
            new Uri("/api/v1/auth/external/google/callback", UriKind.Relative), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task SigninGoogle_WhenUserDeniesConsent_RedirectsToCallback_NotServerError()
    {
        // 使用者在 Google 同意畫面按「拒絕」(access_denied)：OAuth 中介層應走 AccessDeniedPath 優雅導回 callback，
        // 而非冒泡成 500（finding：未處理會變 HTTP 500）。
        using var client = EnabledFactory().CreateClient(NoRedirect);

        using var response = await client.GetAsync(
            new Uri("/signin-google?error=access_denied", UriKind.Relative), TestContext.Current.CancellationToken);

        Assert.NotEqual(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("/api/v1/auth/external/google/callback", response.Headers.Location!.OriginalString, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SigninGoogle_WhenCorrelationCookieMissing_RedirectsToCallback_NotServerError()
    {
        // correlation/state cookie 遺失或過期（使用者停留過久、清 cookie，或攻擊者直打回呼）：RemoteFailure 應由
        // OnRemoteFailure 優雅導回 callback，而非冒泡成 500。
        using var client = EnabledFactory().CreateClient(NoRedirect);

        using var response = await client.GetAsync(
            new Uri("/signin-google?code=fake-auth-code&state=fake-state", UriKind.Relative),
            TestContext.Current.CancellationToken);

        Assert.NotEqual(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("/api/v1/auth/external/google/callback", response.Headers.Location!.OriginalString, StringComparison.Ordinal);
    }
}
