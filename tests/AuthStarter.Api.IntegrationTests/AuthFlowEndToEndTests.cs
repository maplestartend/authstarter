using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AuthStarter.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

namespace AuthStarter.Api.IntegrationTests;

/// <summary>
/// 認證流程（M5–M8）的端到端整合測試：完整 HTTP pipeline（controller→handler→service）+ Testcontainers Postgres。
/// 涵蓋面試核心——登入簽發一對權杖、refresh <strong>輪替</strong>，以及 <strong>重用偵測</strong>（重放已輪替的 refresh
/// 會撤銷整個 family）這條端到端路徑（service 層另有 <c>RefreshTokenServiceTests</c> 覆蓋），外加登出冪等、通用錯誤
/// （防列舉）與密碼重設/信箱確認的端點行為。
/// </summary>
public sealed class AuthFlowEndToEndTests(AuthWebAppFactory factory, PostgresContainerFixture db)
    : IClassFixture<AuthWebAppFactory>, IAsyncLifetime
{
    /// <summary>每個測試前以 Respawn 清空共用容器的資料，確保測試彼此隔離。</summary>
    public ValueTask InitializeAsync() => db.ResetAsync(TestContext.Current.CancellationToken);

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private const string Password = "Correct-Horse-9-Battery";

    private static string UniqueEmail() => $"auth-e2e-{Guid.NewGuid():N}@example.com";

    // 直接以 UserManager 植入「已確認信箱」的使用者（避開信箱確認流程，聚焦權杖生命週期）。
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

    // 登入並取出一對權杖（未啟用 2FA 的使用者）。
    private static async Task<(string AccessToken, string RefreshToken)> LoginAsync(HttpClient client, string email)
    {
        var response = await client.PostAsJsonAsync(
            "/api/v1/auth/login", new { Email = email, Password }, TestContext.Current.CancellationToken);
        response.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(
            await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.False(doc.RootElement.GetProperty("requiresTwoFactor").GetBoolean());
        var tokens = doc.RootElement.GetProperty("tokens");
        return (tokens.GetProperty("accessToken").GetString()!, tokens.GetProperty("refreshToken").GetString()!);
    }

    private static async Task<HttpResponseMessage> RefreshAsync(HttpClient client, string refreshToken) =>
        await client.PostAsJsonAsync(
            "/api/v1/auth/refresh", new { RefreshToken = refreshToken }, TestContext.Current.CancellationToken);

    private static async Task<string> ReadRefreshTokenAsync(HttpResponseMessage response)
    {
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        return doc.RootElement.GetProperty("refreshToken").GetString()!;
    }

    [Fact]
    public async Task Login_returns_a_token_pair_for_a_confirmed_user()
    {
        var email = await SeedConfirmedUserAsync();
        var client = factory.CreateClient();

        var (accessToken, refreshToken) = await LoginAsync(client, email);

        Assert.False(string.IsNullOrWhiteSpace(accessToken));
        Assert.False(string.IsNullOrWhiteSpace(refreshToken));

        // access token 確實可用於受保護端點（端到端證明 JWT 簽發＋驗章接線無誤）。
        client.DefaultRequestHeaders.Authorization = new("Bearer", accessToken);
        var me = await client.GetAsync(new Uri("/api/v1/users/me", UriKind.Relative), TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
    }

    [Fact]
    public async Task Refresh_rotates_to_a_new_token_pair()
    {
        var email = await SeedConfirmedUserAsync();
        var client = factory.CreateClient();
        var (_, refreshToken) = await LoginAsync(client, email);

        var rotated = await RefreshAsync(client, refreshToken);

        Assert.Equal(HttpStatusCode.OK, rotated.StatusCode);
        var newRefresh = await ReadRefreshTokenAsync(rotated);
        Assert.NotEqual(refreshToken, newRefresh); // 輪替：發新值
    }

    [Fact]
    public async Task Reusing_a_rotated_refresh_token_revokes_the_whole_family()
    {
        // 面試核心、計畫指定的端到端不變式：refresh 輪替後，重放舊（已撤銷）token＝視為竊用 → 撤整個 family，
        // 連剛輪替出來、原本有效的接替者也一併失效，強制重新登入。
        var email = await SeedConfirmedUserAsync();
        var client = factory.CreateClient();
        var (_, original) = await LoginAsync(client, email);

        var rotated = await RefreshAsync(client, original);
        Assert.Equal(HttpStatusCode.OK, rotated.StatusCode);
        var successor = await ReadRefreshTokenAsync(rotated);

        // 重放已撤銷的 original → 觸發重用偵測 → 401。
        var reuse = await RefreshAsync(client, original);
        Assert.Equal(HttpStatusCode.Unauthorized, reuse.StatusCode);

        // family 已被撤銷：原本有效的接替者現在也用不了。
        var successorAfterRevoke = await RefreshAsync(client, successor);
        Assert.Equal(HttpStatusCode.Unauthorized, successorAfterRevoke.StatusCode);
    }

    [Fact]
    public async Task Logout_revokes_the_refresh_token_and_is_idempotent()
    {
        var email = await SeedConfirmedUserAsync();
        var client = factory.CreateClient();
        var (_, refreshToken) = await LoginAsync(client, email);

        var logout = await client.PostAsJsonAsync(
            "/api/v1/auth/logout", new { RefreshToken = refreshToken }, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);

        // 冪等：再次登出同一 token 仍回 204。
        var again = await client.PostAsJsonAsync(
            "/api/v1/auth/logout", new { RefreshToken = refreshToken }, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NoContent, again.StatusCode);

        // 已撤銷的 token 不能再刷新（重放 → 401）。
        var afterLogout = await RefreshAsync(client, refreshToken);
        Assert.Equal(HttpStatusCode.Unauthorized, afterLogout.StatusCode);
    }

    [Fact]
    public async Task Login_with_wrong_password_returns_generic_401()
    {
        var email = await SeedConfirmedUserAsync();
        var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync(
            "/api/v1/auth/login", new { Email = email, Password = "wrong-password-000" }, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Register_returns_the_same_generic_message_for_new_and_duplicate_email()
    {
        // 反列舉：全新信箱與已存在信箱回傳<strong>完全相同</strong>的 200 中性訊息（差異由 handler 抹平）。
        var client = factory.CreateClient();
        var email = UniqueEmail();

        var first = await client.PostAsJsonAsync(
            "/api/v1/auth/register", new { Email = email, Password }, TestContext.Current.CancellationToken);
        var second = await client.PostAsJsonAsync(
            "/api/v1/auth/register", new { Email = email, Password }, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Equal(
            await first.Content.ReadAsStringAsync(TestContext.Current.CancellationToken),
            await second.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task ForgotPassword_returns_a_generic_200_even_for_unknown_email()
    {
        var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync(
            "/api/v1/auth/forgot-password", new { Email = UniqueEmail() }, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task ConfirmEmail_with_an_invalid_token_is_rejected()
    {
        var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync(
            "/api/v1/auth/confirm-email",
            new { UserId = Guid.NewGuid(), Token = "not-a-valid-token" },
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task ResetPassword_with_an_invalid_token_is_rejected()
    {
        var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync(
            "/api/v1/auth/reset-password",
            new { Email = UniqueEmail(), Token = "not-a-valid-token", NewPassword = "Brand-New-Password-7" },
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
}
