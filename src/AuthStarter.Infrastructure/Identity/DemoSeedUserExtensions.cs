using AuthStarter.Application.Common.Interfaces;
using AuthStarter.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;

namespace AuthStarter.Infrastructure;

/// <summary>
/// 選配的 demo 帳號 seed（config-gated，見 <see cref="DemoSeedUserOptions"/>）：啟用時於啟動流程建立一個
/// 信箱已確認的示範帳號，供公開 demo 直接登入。走既有的 <see cref="UserManager{TUser}"/> 建立路徑，
/// 因此 Argon2id 雜湊、Identity 密碼政策與欄位預設（PII 欄位為 <c>null</c>、無需加密/blind index 寫入）
/// 全部沿用正式註冊的行為。<strong>冪等且自癒</strong>：帳號已存在（含並發 replica 搶先建立）時不重複建立，
/// 但會把訪客對共享帳號的破壞性變更重置回已知狀態——設定檔密碼、2FA 關閉、移除全部 passkey、信箱已確認
/// （否則任何訪客啟用 2FA 就能讓所有人的「Use the demo account」卡死）。筆記等一般資料刻意不動。
/// 密碼不符 Identity 政策或其他失敗＝擲例外＝啟動快速失敗（絕不帶著壞掉的 demo 設定對外服務）。
/// </summary>
public static class DemoSeedUserExtensions
{
    public static async Task SeedDemoUserAsync(
        this IServiceProvider services, CancellationToken cancellationToken = default)
    {
        await using var scope = services.CreateAsyncScope();

        var options = scope.ServiceProvider.GetRequiredService<IOptions<DemoSeedUserOptions>>().Value;
        if (!options.Enabled)
        {
            return;
        }

        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>()
            .CreateLogger(typeof(DemoSeedUserExtensions));

        // 帳號已存在（前次啟動已建立）：不重複建立，但把訪客的破壞性變更重置回已知狀態。
        if (await userManager.FindByEmailAsync(options.Email) is { } existing)
        {
            var refreshTokens = scope.ServiceProvider.GetRequiredService<IRefreshTokenService>();
            await ResetDemoUserAsync(userManager, refreshTokens, existing, options, logger, cancellationToken);
            return;
        }

        // EmailConfirmed=true：demo 帳號要能直接登入（RequireConfirmedEmail=true 會擋未確認的信箱），
        // 與整合測試植入已確認使用者的做法一致。
        var user = new AppUser { UserName = options.Email, Email = options.Email, EmailConfirmed = true };

        IdentityResult result;
        try
        {
            result = await userManager.CreateAsync(user, options.Password);
        }
        catch (DbUpdateException exception) when (IsUniqueViolation(exception))
        {
            // 並發競態：多個 replica 同時啟動、同時通過 FindByEmailAsync 的檢查後，輸家會撞上
            // NormalizedEmail 的 DB 唯一索引。帳號已由贏家建立＝目的已達成，視同冪等略過。
            logger.LogInformation("Demo seed user was created concurrently by another replica; skipping");
            return;
        }

        if (!result.Succeeded)
        {
            // 密碼政策不符等建立失敗＝設定錯誤，快速失敗（訊息只含錯誤描述，絕不含密碼本身）。
            var errors = string.Join("; ", result.Errors.Select(error => $"{error.Code}: {error.Description}"));
            throw new InvalidOperationException(
                $"Demo:SeedUser is enabled but the demo user could not be created: {errors}");
        }

        logger.LogInformation("Demo seed user created (Email={Email})", options.Email);
    }

    /// <summary>
    /// 共享 demo 帳號的自癒：訪客可能改密碼、啟用 2FA、掛 passkey 或觸發鎖定，把帳號玩到無法登入。
    /// 每次啟動重置回已知狀態；密碼只在與設定檔不符時才重設（避免每次開機都做一次 Argon2id 重雜湊）。
    /// 有任何變更時同時撤銷該帳號全部 refresh token——沿用密碼重設的不變式（既存 session 全數失效），
    /// 否則搞破壞的訪客可拿手上的 token 續命、立刻再把帳號玩壞一次。
    /// </summary>
    private static async Task ResetDemoUserAsync(
        UserManager<AppUser> userManager,
        IRefreshTokenService refreshTokens,
        AppUser user,
        DemoSeedUserOptions options,
        ILogger logger,
        CancellationToken cancellationToken)
    {
        var changed = false;

        if (!user.EmailConfirmed)
        {
            user.EmailConfirmed = true;
            if (AnotherReplicaWon(await userManager.UpdateAsync(user), logger, options))
            {
                return;
            }
            changed = true;
        }

        if (!await userManager.CheckPasswordAsync(user, options.Password))
        {
            if (AnotherReplicaWon(await userManager.RemovePasswordAsync(user), logger, options))
            {
                return;
            }
            if (AnotherReplicaWon(await userManager.AddPasswordAsync(user, options.Password), logger, options))
            {
                return;
            }
            changed = true;
        }

        if (await userManager.GetTwoFactorEnabledAsync(user))
        {
            if (AnotherReplicaWon(await userManager.SetTwoFactorEnabledAsync(user, enabled: false), logger, options))
            {
                return;
            }
            if (AnotherReplicaWon(await userManager.ResetAuthenticatorKeyAsync(user), logger, options))
            {
                return;
            }
            changed = true;
        }

        foreach (var passkey in await userManager.GetPasskeysAsync(user))
        {
            if (AnotherReplicaWon(await userManager.RemovePasskeyAsync(user, passkey.CredentialId), logger, options))
            {
                return;
            }
            changed = true;
        }

        // 鎖定狀態也要清：否則 log 說已重置，登入卻還被鎖住最長 15 分鐘
        // （與 IdentityService.ResetPasswordAsync 的先例一致）。
        if (await userManager.GetAccessFailedCountAsync(user) > 0)
        {
            if (AnotherReplicaWon(await userManager.ResetAccessFailedCountAsync(user), logger, options))
            {
                return;
            }
            changed = true;
        }

        if (await userManager.GetLockoutEndDateAsync(user) is not null)
        {
            if (AnotherReplicaWon(await userManager.SetLockoutEndDateAsync(user, lockoutEnd: null), logger, options))
            {
                return;
            }
            changed = true;
        }

        if (changed)
        {
            await refreshTokens.RevokeAllForUserAsync(user.Id, cancellationToken);
            logger.LogInformation("Demo seed user reset to its known state (Email={Email})", options.Email);
        }
        else
        {
            logger.LogInformation("Demo seed user already exists; skipping (Email={Email})", options.Email);
        }
    }

    /// <summary>
    /// 併發競態：多個 replica 同時重置時，輸家會撞上 ConcurrencyStamp 的樂觀並發檢查
    /// （<c>ConcurrencyFailure</c>）。狀態已由贏家修復＝目的已達成，記錄後略過即可——
    /// 與建立路徑對 DB 唯一索引競態（23505）的處理對等。其他失敗仍視為設定／資料異常，快速失敗。
    /// </summary>
    private static bool AnotherReplicaWon(IdentityResult result, ILogger logger, DemoSeedUserOptions options)
    {
        if (result.Succeeded)
        {
            return false;
        }

        if (result.Errors.Any(error => error.Code == nameof(IdentityErrorDescriber.ConcurrencyFailure)))
        {
            logger.LogInformation(
                "Demo seed user was reset concurrently by another replica; skipping (Email={Email})", options.Email);
            return true;
        }

        ThrowIfFailed(result, "reset the demo user");
        return false; // 不可達：ThrowIfFailed 已擲例外
    }

    // 重置失敗＝設定或資料異常，啟動快速失敗（訊息只含錯誤描述，絕不含密碼本身）。
    private static void ThrowIfFailed(IdentityResult result, string action)
    {
        if (result.Succeeded)
        {
            return;
        }

        var errors = string.Join("; ", result.Errors.Select(error => $"{error.Code}: {error.Description}"));
        throw new InvalidOperationException($"Demo:SeedUser could not {action} for the demo user: {errors}");
    }

    // 與 IdentityService 的判斷一致：例外鏈中的 PostgreSQL 唯一性違反（SqlState 23505）。
    private static bool IsUniqueViolation(DbUpdateException exception) =>
        exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation };
}
