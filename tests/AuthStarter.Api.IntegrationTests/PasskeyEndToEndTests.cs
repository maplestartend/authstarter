using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AuthStarter.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

namespace AuthStarter.Api.IntegrationTests;

/// <summary>
/// Passkey 端到端整合測試：以真實 HTTP pipeline + Testcontainers Postgres + <see cref="VirtualAuthenticator"/>
/// （ES256 虛擬驗證器）跑完整流程——登入取得 access token → 註冊 passkey（attestation）→ 列出 → passwordless 登入
/// （assertion）換得我們自簽的 JWT。驗證 .NET 10 Identity 內建 passkey 與我們的 JWT 簽發確實整合無誤。
/// </summary>
public sealed class PasskeyEndToEndTests(PasskeyWebAppFactory factory, PostgresContainerFixture db)
    : IClassFixture<PasskeyWebAppFactory>, IAsyncLifetime
{
    /// <summary>每個測試前以 Respawn 清空共用容器的資料，確保測試彼此隔離。</summary>
    public ValueTask InitializeAsync() => db.ResetAsync(TestContext.Current.CancellationToken);

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private const string Password = "Correct-Horse-9-Battery";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static string UniqueEmail() => $"passkey-e2e-{Guid.NewGuid():N}@example.com";

    // 直接以 UserManager 植入一個「已確認信箱」的使用者（避開信箱確認流程，聚焦 passkey）。
    private async Task<string> SeedConfirmedUserAsync()
    {
        var email = UniqueEmail();
        using var scope = factory.Services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var user = new AppUser { UserName = email, Email = email, EmailConfirmed = true };
        var result = await userManager.CreateAsync(user, Password);
        Assert.True(result.Succeeded);
        return email;
    }

    private static async Task<string> LoginForAccessTokenAsync(HttpClient client, string email)
    {
        var response = await client.PostAsJsonAsync(
            "/api/v1/auth/login", new { Email = email, Password }, TestContext.Current.CancellationToken);
        response.EnsureSuccessStatusCode();

        using var doc = JsonDocument.Parse(
            await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        return doc.RootElement.GetProperty("tokens").GetProperty("accessToken").GetString()!;
    }

    [Fact]
    public async Task Register_then_passwordless_login_with_a_passkey_issues_jwt()
    {
        var email = await SeedConfirmedUserAsync();
        var authenticator = new VirtualAuthenticator();

        // ── 註冊 passkey（需登入）。同一 client 讓 challenge cookie 來回。──────────────
        var registerClient = factory.CreateClient();
        var accessToken = await LoginForAccessTokenAsync(registerClient, email);
        registerClient.DefaultRequestHeaders.Authorization = new("Bearer", accessToken);

        var beginResponse = await registerClient.PostAsync(
            "/api/v1/auth/passkeys/register/begin", content: null, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, beginResponse.StatusCode);
        var creationOptions = await beginResponse.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        var attestation = authenticator.CreateAttestation(creationOptions);
        var completeResponse = await registerClient.PostAsJsonAsync(
            "/api/v1/auth/passkeys/register/complete",
            new { CredentialJson = attestation, Name = "virtual key" },
            TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, completeResponse.StatusCode);

        // ── 列出 passkeys：應含剛註冊的那把。───────────────────────────────────────
        var listResponse = await registerClient.GetAsync(
            "/api/v1/auth/passkeys", TestContext.Current.CancellationToken);
        listResponse.EnsureSuccessStatusCode();
        using (var listDoc = JsonDocument.Parse(
            await listResponse.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)))
        {
            var passkeys = listDoc.RootElement.GetProperty("passkeys");
            Assert.Equal(1, passkeys.GetArrayLength());
            Assert.Equal("virtual key", passkeys[0].GetProperty("name").GetString());
            Assert.Equal(authenticator.CredentialIdBase64Url, passkeys[0].GetProperty("credentialId").GetString());
        }

        // ── passwordless 登入（新 client，無 bearer）：assertion → 我們的 JWT。──────────
        var loginClient = factory.CreateClient();
        var loginBeginResponse = await loginClient.PostAsJsonAsync(
            "/api/v1/auth/passkeys/login/begin", new { Email = email }, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, loginBeginResponse.StatusCode);
        var requestOptions = await loginBeginResponse.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        var assertion = authenticator.CreateAssertion(requestOptions);
        var loginCompleteResponse = await loginClient.PostAsJsonAsync(
            "/api/v1/auth/passkeys/login/complete",
            new { CredentialJson = assertion },
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, loginCompleteResponse.StatusCode);
        using var tokensDoc = JsonDocument.Parse(
            await loginCompleteResponse.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        var issuedAccessToken = tokensDoc.RootElement.GetProperty("accessToken").GetString();
        var issuedRefreshToken = tokensDoc.RootElement.GetProperty("refreshToken").GetString();
        Assert.False(string.IsNullOrWhiteSpace(issuedAccessToken));
        Assert.False(string.IsNullOrWhiteSpace(issuedRefreshToken));
    }

    [Fact]
    public async Task Passkey_login_begin_is_anonymous_and_returns_options_even_for_unknown_email()
    {
        // 反列舉：未知 email 也回有效 request options（不洩漏該 email 是否存在或有無 passkey）。
        var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync(
            "/api/v1/auth/passkeys/login/begin",
            new { Email = $"nobody-{Guid.NewGuid():N}@example.com" },
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var doc = JsonDocument.Parse(
            await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.True(doc.RootElement.TryGetProperty("challenge", out _));
    }

    [Fact]
    public async Task Passkey_management_requires_authentication()
    {
        var client = factory.CreateClient();

        var response = await client.GetAsync("/api/v1/auth/passkeys", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task LoginComplete_without_a_prior_begin_returns_401_not_500()
    {
        // 對抗式審查 finding（high）：未先呼叫 login/begin（無 challenge cookie）就 POST login/complete 時，
        // 底層 PerformPasskeyAssertionAsync 會拋 InvalidOperationException；必須被轉成通用 401，而非未處理的 500
        //（否則匿名端點可被穩定打出 500、且 500 vs 401 的差異會削弱反列舉）。
        var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync(
            "/api/v1/auth/passkeys/login/complete",
            new { CredentialJson = "{\"id\":\"x\",\"type\":\"public-key\",\"response\":{}}" },
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}
