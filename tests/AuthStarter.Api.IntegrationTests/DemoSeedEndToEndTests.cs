using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AuthStarter.Infrastructure;
using AuthStarter.Infrastructure.Identity;
using AuthStarter.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AuthStarter.Api.IntegrationTests;

/// <summary>
/// Demo seed 帳號（<c>Demo:SeedUser</c>）的端到端整合測試：完整 HTTP pipeline + Testcontainers Postgres。
/// 驗證公開 demo 的關鍵行為——(1) 啟動流程建立的示範帳號<strong>信箱已確認、可直接登入</strong>
/// （走既有 UserManager 路徑，Argon2id 雜湊端到端生效）；(2) seed <strong>冪等</strong>：重複執行不重複建立；
/// (3) <strong>自癒</strong>：訪客對共享 demo 帳號的破壞性變更（改密碼、啟用 2FA、掛 passkey）在下次啟動
/// 全部重置——否則任何訪客啟用 2FA 就能讓所有人的「Use the demo account」卡死。
/// 設定驗證（啟用卻缺 Email/Password 即快速失敗）由 <c>DemoSeedUserOptionsValidatorTests</c> 覆蓋。
/// </summary>
public sealed class DemoSeedEndToEndTests(DemoSeedWebAppFactory factory, PostgresContainerFixture db)
    : IClassFixture<DemoSeedWebAppFactory>, IAsyncLifetime
{
    /// <summary>
    /// 每個測試前以 Respawn 清空共用容器的資料，再重跑一次 seed——首個測試由 host 啟動時的 seed 建立帳號
    /// （此處的顯式呼叫為冪等 no-op）；其後的測試因資料已被清空，靠顯式呼叫重建，避免測試間的順序耦合。
    /// </summary>
    public async ValueTask InitializeAsync()
    {
        await db.ResetAsync(TestContext.Current.CancellationToken);
        await factory.Services.SeedDemoUserAsync(TestContext.Current.CancellationToken);
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task Seeded_demo_user_can_log_in_and_call_a_protected_endpoint()
    {
        var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new { Email = DemoSeedWebAppFactory.DemoEmail, Password = DemoSeedWebAppFactory.DemoPassword },
            TestContext.Current.CancellationToken);

        // 登入成功＝帳號存在、信箱已確認（RequireConfirmedEmail）、Argon2id 驗證通過。
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var doc = JsonDocument.Parse(
            await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        var accessToken = doc.RootElement.GetProperty("tokens").GetProperty("accessToken").GetString();
        Assert.False(string.IsNullOrWhiteSpace(accessToken));

        // access token 可用於受保護端點（端到端證明 demo 帳號的權杖確實可用）。
        client.DefaultRequestHeaders.Authorization = new("Bearer", accessToken);
        var me = await client.GetAsync(new Uri("/api/v1/users/me", UriKind.Relative), TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
    }

    [Fact]
    public async Task Seeding_is_idempotent_and_never_duplicates_the_account()
    {
        // 再跑兩次 seed（模擬重啟）：不得重複建立。
        await factory.Services.SeedDemoUserAsync(TestContext.Current.CancellationToken);
        await factory.Services.SeedDemoUserAsync(TestContext.Current.CancellationToken);

        using var scope = factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var count = await context.Users.CountAsync(
            user => user.Email == DemoSeedWebAppFactory.DemoEmail, TestContext.Current.CancellationToken);
        Assert.Equal(1, count);

        // 未被動過的帳號經 seed 後狀態不變：信箱仍為已確認、密碼仍可登入。
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var user = await userManager.FindByEmailAsync(DemoSeedWebAppFactory.DemoEmail);
        Assert.NotNull(user);
        Assert.True(user!.EmailConfirmed);
        Assert.True(await userManager.CheckPasswordAsync(user, DemoSeedWebAppFactory.DemoPassword));
    }

    [Fact]
    public async Task Seeding_resets_visitor_mutations_so_the_demo_login_always_works()
    {
        string rawRefreshToken;

        // 模擬訪客把共享 demo 帳號玩壞：持有 session、改密碼、啟用 2FA、掛一支 passkey、觸發鎖定。
        using (var scope = factory.Services.CreateScope())
        {
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            var user = await userManager.FindByEmailAsync(DemoSeedWebAppFactory.DemoEmail);
            Assert.NotNull(user);

            var refreshTokens = scope.ServiceProvider.GetRequiredService<AuthStarter.Application.Common.Interfaces.IRefreshTokenService>();
            rawRefreshToken = (await refreshTokens.IssueAsync(user!.Id, TestContext.Current.CancellationToken)).Token;

            Assert.True((await userManager.RemovePasswordAsync(user)).Succeeded);
            Assert.True((await userManager.AddPasswordAsync(user, "Visitor-Chaos-2026!")).Succeeded);
            await userManager.ResetAuthenticatorKeyAsync(user);
            Assert.True((await userManager.SetTwoFactorEnabledAsync(user, true)).Succeeded);
            var passkey = new UserPasskeyInfo(
                credentialId: [1, 2, 3, 4],
                publicKey: [5, 6, 7, 8],
                createdAt: DateTimeOffset.UtcNow,
                signCount: 0,
                transports: null,
                isUserVerified: true,
                isBackupEligible: false,
                isBackedUp: false,
                attestationObject: [],
                clientDataJson: []);
            Assert.True((await userManager.AddOrUpdatePasskeyAsync(user, passkey)).Succeeded);
            // 機器人連續打錯密碼把帳號鎖住的情境。
            Assert.True((await userManager.AccessFailedAsync(user)).Succeeded);
            Assert.True((await userManager.SetLockoutEndDateAsync(user, DateTimeOffset.UtcNow.AddMinutes(15))).Succeeded);
        }

        // 重啟（重跑 seed）：demo 帳號必須回到已知狀態，「Use the demo account」永遠可用。
        await factory.Services.SeedDemoUserAsync(TestContext.Current.CancellationToken);

        using var verifyScope = factory.Services.CreateScope();
        var verifyManager = verifyScope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var reset = await verifyManager.FindByEmailAsync(DemoSeedWebAppFactory.DemoEmail);
        Assert.NotNull(reset);
        Assert.True(reset!.EmailConfirmed);
        Assert.True(await verifyManager.CheckPasswordAsync(reset, DemoSeedWebAppFactory.DemoPassword));
        Assert.False(await verifyManager.GetTwoFactorEnabledAsync(reset));
        Assert.Empty(await verifyManager.GetPasskeysAsync(reset));
        // 鎖定必須解除、失敗計數歸零——否則 log 說已重置、登入卻仍被鎖 15 分鐘。
        Assert.False(await verifyManager.IsLockedOutAsync(reset));
        Assert.Equal(0, await verifyManager.GetAccessFailedCountAsync(reset));
        // 搞破壞訪客手上的 refresh token 必須被撤銷——重置不能只賽跑不根治。
        var verifyTokens = verifyScope.ServiceProvider.GetRequiredService<AuthStarter.Application.Common.Interfaces.IRefreshTokenService>();
        var rotation = await verifyTokens.RotateAsync(rawRefreshToken, TestContext.Current.CancellationToken);
        Assert.True(rotation.IsError);
    }
}
