using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AuthStarter.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

namespace AuthStarter.Api.IntegrationTests;

/// <summary>
/// TOTP 兩步驟驗證（M8b）的端到端整合測試：完整 HTTP pipeline + Testcontainers Postgres + 測試端自算 RFC 6238 TOTP
/// （見 <see cref="Totp"/>）。涵蓋 <c>TwoFactorController</c>（status/enroll/confirm/disable）與 <c>login/2fa</c> 兩階段
/// 登入——含面試核心安全點：<strong>MFA 暫時權杖不可當 access token 使用</strong>（封死 2FA 繞過），以及 recovery code 登入。
/// </summary>
public sealed class TwoFactorEndToEndTests(AuthWebAppFactory factory, PostgresContainerFixture db)
    : IClassFixture<AuthWebAppFactory>, IAsyncLifetime
{
    /// <summary>每個測試前以 Respawn 清空共用容器的資料，確保測試彼此隔離。</summary>
    public ValueTask InitializeAsync() => db.ResetAsync(TestContext.Current.CancellationToken);

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private const string Password = "Correct-Horse-9-Battery";

    private static string UniqueEmail() => $"2fa-e2e-{Guid.NewGuid():N}@example.com";

    private async Task<string> SeedConfirmedUserAsync()
    {
        var email = UniqueEmail();
        using var scope = factory.Services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var result = await userManager.CreateAsync(
            new AppUser { UserName = email, Email = email, EmailConfirmed = true }, Password);
        Assert.True(result.Succeeded);
        return email;
    }

    // 登入並回傳 access token（要求使用者尚未啟用 2FA）。
    private static async Task<string> LoginForAccessTokenAsync(HttpClient client, string email)
    {
        var response = await client.PostAsJsonAsync(
            "/api/v1/auth/login", new { Email = email, Password }, TestContext.Current.CancellationToken);
        response.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.False(doc.RootElement.GetProperty("requiresTwoFactor").GetBoolean());
        return doc.RootElement.GetProperty("tokens").GetProperty("accessToken").GetString()!;
    }

    // 已掛上 bearer 的 client（使用者尚未啟用 2FA）。
    private async Task<HttpClient> AuthenticatedClientAsync(string email)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new("Bearer", await LoginForAccessTokenAsync(client, email));
        return client;
    }

    // 對已登入的 client 完成 2FA 設定，回傳（共享密鑰, recovery codes）。
    private static async Task<(string SharedKey, IReadOnlyList<string> RecoveryCodes)> EnableTwoFactorAsync(HttpClient client)
    {
        var enroll = await client.PostAsync("/api/v1/auth/2fa/enroll", content: null, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, enroll.StatusCode);
        using var enrollDoc = JsonDocument.Parse(await enroll.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        var sharedKey = enrollDoc.RootElement.GetProperty("sharedKey").GetString()!;

        var confirm = await client.PostAsJsonAsync(
            "/api/v1/auth/2fa/enroll/confirm", new { Code = Totp.Compute(sharedKey) }, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, confirm.StatusCode);
        using var confirmDoc = JsonDocument.Parse(await confirm.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        var recoveryCodes = confirmDoc.RootElement.GetProperty("recoveryCodes")
            .EnumerateArray().Select(code => code.GetString()!).ToList();

        return (sharedKey, recoveryCodes);
    }

    // 登入第一階段：取得 2FA 挑戰的 MFA 暫時權杖（要求使用者已啟用 2FA）。
    private async Task<string> LoginForMfaTokenAsync(string email)
    {
        var client = factory.CreateClient();
        var response = await client.PostAsJsonAsync(
            "/api/v1/auth/login", new { Email = email, Password }, TestContext.Current.CancellationToken);
        response.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.True(doc.RootElement.GetProperty("requiresTwoFactor").GetBoolean());
        return doc.RootElement.GetProperty("twoFactor").GetProperty("mfaToken").GetString()!;
    }

    [Fact]
    public async Task Enroll_confirm_then_two_factor_login_with_totp_succeeds()
    {
        var email = await SeedConfirmedUserAsync();
        var client = await AuthenticatedClientAsync(email);

        // 設定前：未啟用。
        var statusBefore = await client.GetFromJsonAsync<JsonElement>(
            "/api/v1/auth/2fa/status", TestContext.Current.CancellationToken);
        Assert.False(statusBefore.GetProperty("isEnabled").GetBoolean());

        var (sharedKey, recoveryCodes) = await EnableTwoFactorAsync(client);
        Assert.Equal(10, recoveryCodes.Count);

        // 設定後：已啟用、10 組 recovery codes。
        var statusAfter = await client.GetFromJsonAsync<JsonElement>(
            "/api/v1/auth/2fa/status", TestContext.Current.CancellationToken);
        Assert.True(statusAfter.GetProperty("isEnabled").GetBoolean());
        Assert.Equal(10, statusAfter.GetProperty("remainingRecoveryCodes").GetInt32());

        // 第二次登入：第一階段回 2FA 挑戰，再以 TOTP 完成 login/2fa 換得一對權杖。
        var mfaToken = await LoginForMfaTokenAsync(email);
        var loginClient = factory.CreateClient();
        var twoFa = await loginClient.PostAsJsonAsync(
            "/api/v1/auth/login/2fa",
            new { MfaToken = mfaToken, Code = Totp.Compute(sharedKey) },
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, twoFa.StatusCode);
        using var tokens = JsonDocument.Parse(await twoFa.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.False(string.IsNullOrWhiteSpace(tokens.RootElement.GetProperty("accessToken").GetString()));
        Assert.False(string.IsNullOrWhiteSpace(tokens.RootElement.GetProperty("refreshToken").GetString()));
    }

    [Fact]
    public async Task Mfa_pending_token_cannot_be_used_as_an_access_token()
    {
        // 面試核心安全點：MFA 暫時權杖有獨立 audience + purpose claim，普通 JwtBearer 不認 → 拿它打受保護端點回 401，
        // 杜絕「跳過第二因素」的繞過。
        var email = await SeedConfirmedUserAsync();
        var enrollClient = await AuthenticatedClientAsync(email);
        await EnableTwoFactorAsync(enrollClient);

        var mfaToken = await LoginForMfaTokenAsync(email);
        var probeClient = factory.CreateClient();
        probeClient.DefaultRequestHeaders.Authorization = new("Bearer", mfaToken);

        var response = await probeClient.GetAsync(
            new Uri("/api/v1/auth/2fa/status", UriKind.Relative), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Login_with_a_recovery_code_completes_two_factor()
    {
        var email = await SeedConfirmedUserAsync();
        var client = await AuthenticatedClientAsync(email);
        var (_, recoveryCodes) = await EnableTwoFactorAsync(client);

        var mfaToken = await LoginForMfaTokenAsync(email);
        var loginClient = factory.CreateClient();
        var twoFa = await loginClient.PostAsJsonAsync(
            "/api/v1/auth/login/2fa",
            new { MfaToken = mfaToken, Code = recoveryCodes[0], IsRecoveryCode = true },
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, twoFa.StatusCode);
        using var tokens = JsonDocument.Parse(await twoFa.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.False(string.IsNullOrWhiteSpace(tokens.RootElement.GetProperty("accessToken").GetString()));
    }

    [Fact]
    public async Task Disable_turns_two_factor_back_off()
    {
        var email = await SeedConfirmedUserAsync();
        var client = await AuthenticatedClientAsync(email);
        var (sharedKey, _) = await EnableTwoFactorAsync(client);

        var disable = await client.PostAsJsonAsync(
            "/api/v1/auth/2fa/disable", new { Code = Totp.Compute(sharedKey) }, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, disable.StatusCode);

        var status = await client.GetFromJsonAsync<JsonElement>(
            "/api/v1/auth/2fa/status", TestContext.Current.CancellationToken);
        Assert.False(status.GetProperty("isEnabled").GetBoolean());
    }

    [Fact]
    public async Task TwoFactor_management_requires_authentication()
    {
        var client = factory.CreateClient();

        var response = await client.GetAsync(
            new Uri("/api/v1/auth/2fa/status", UriKind.Relative), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}
