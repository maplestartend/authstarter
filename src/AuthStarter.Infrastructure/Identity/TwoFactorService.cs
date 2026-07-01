using System.Text;
using AuthStarter.Application.Common.Interfaces;
using ErrorOr;
using Microsoft.AspNetCore.Identity;

namespace AuthStarter.Infrastructure.Identity;

/// <summary>
/// <see cref="ITwoFactorService"/> 的實作：把 ASP.NET Core Identity 的 <see cref="UserManager{TUser}"/> 上
/// 與 TOTP 2FA 相關的操作（authenticator key、recovery codes、<c>TwoFactorEnabled</c>）包進 Application 的 port。
/// 註冊為 Scoped（相依 scoped 的 UserManager）。所有第二因素驗證失敗都會累計帳號失敗次數（達門檻即鎖定）。
/// </summary>
/// <remarks>
/// 共享密鑰與 recovery codes 都存在 Identity 既有的 <c>AspNetUserTokens</c>，<c>TwoFactorEnabled</c> 是
/// <c>AspNetUsers</c> 的欄位——皆由 M3 的 IdentityDbContext schema 提供，故 M8b 無需 migration。
/// otpauth 的 issuer 標籤固定為 "AuthStarter"（顯示於驗證器 app）。
/// </remarks>
internal sealed class TwoFactorService(UserManager<AppUser> userManager) : ITwoFactorService
{
    private const string AuthenticatorIssuer = "AuthStarter";
    private const int RecoveryCodeCount = 10;

    private static readonly Error UserNotFound =
        Error.NotFound("two_factor.user_not_found", "User not found.");
    private static readonly Error AlreadyEnabled =
        Error.Conflict("two_factor.already_enabled", "Two-factor authentication is already enabled.");
    private static readonly Error NotEnabled =
        Error.Conflict("two_factor.not_enabled", "Two-factor authentication is not enabled.");
    private static readonly Error InvalidCodeValidation =
        Error.Validation("two_factor.invalid_code", "The verification code is invalid.");
    private static readonly Error InvalidCodeUnauthorized =
        Error.Unauthorized("two_factor.invalid_code", "The verification code is invalid.");

    public async Task<bool> IsEnabledAsync(Guid userId, CancellationToken cancellationToken)
    {
        var user = await userManager.FindByIdAsync(userId.ToString());
        return user is not null && await userManager.GetTwoFactorEnabledAsync(user);
    }

    public async Task<ErrorOr<TwoFactorStatus>> GetStatusAsync(Guid userId, CancellationToken cancellationToken)
    {
        var user = await userManager.FindByIdAsync(userId.ToString());
        if (user is null)
        {
            return UserNotFound;
        }

        var enabled = await userManager.GetTwoFactorEnabledAsync(user);
        var remaining = await userManager.CountRecoveryCodesAsync(user);
        return new TwoFactorStatus(enabled, remaining);
    }

    public async Task<ErrorOr<TwoFactorEnrollment>> StartEnrollmentAsync(Guid userId, CancellationToken cancellationToken)
    {
        var user = await userManager.FindByIdAsync(userId.ToString());
        if (user is null)
        {
            return UserNotFound;
        }

        // 已啟用者拒絕重新設定：重置密鑰會作廢正在使用的驗證器，可能把使用者鎖在外面。
        if (await userManager.GetTwoFactorEnabledAsync(user))
        {
            return AlreadyEnabled;
        }

        // 每次開始設定都產生全新密鑰（避免沿用先前可能外洩的密鑰）。
        await userManager.ResetAuthenticatorKeyAsync(user);
        var key = await userManager.GetAuthenticatorKeyAsync(user);
        var email = await userManager.GetEmailAsync(user) ?? user.Id.ToString();

        return new TwoFactorEnrollment(FormatKey(key!), BuildAuthenticatorUri(email, key!));
    }

    public async Task<ErrorOr<IReadOnlyList<string>>> ConfirmEnrollmentAsync(
        Guid userId, string code, CancellationToken cancellationToken)
    {
        var user = await userManager.FindByIdAsync(userId.ToString());
        if (user is null)
        {
            return UserNotFound;
        }

        if (await userManager.GetTwoFactorEnabledAsync(user))
        {
            return AlreadyEnabled;
        }

        // 確認階段一律以 TOTP 驗證（不接受 recovery code——此時尚未產生）。
        if (!await VerifyTotpAsync(user, code))
        {
            return InvalidCodeValidation;
        }

        await userManager.SetTwoFactorEnabledAsync(user, enabled: true);
        var codes = await userManager.GenerateNewTwoFactorRecoveryCodesAsync(user, RecoveryCodeCount);
        return (codes ?? []).ToList();
    }

    public async Task<ErrorOr<Success>> DisableAsync(Guid userId, string code, CancellationToken cancellationToken)
    {
        var user = await userManager.FindByIdAsync(userId.ToString());
        if (user is null)
        {
            return UserNotFound;
        }

        // 原本就未啟用：冪等成功（不需 code）。
        if (!await userManager.GetTwoFactorEnabledAsync(user))
        {
            return Result.Success;
        }

        // 需以有效的第二因素（TOTP 或 recovery code）證明持有，才能停用（含 lockout 檢查、失敗計數、成功清除）。
        if (!await VerifySecondFactorWithLockoutAsync(user, () => VerifyTotpOrRecoveryAsync(user, code)))
        {
            return InvalidCodeUnauthorized;
        }

        await userManager.SetTwoFactorEnabledAsync(user, enabled: false);
        await userManager.ResetAuthenticatorKeyAsync(user); // 作廢舊密鑰
        return Result.Success;
    }

    public async Task<ErrorOr<IReadOnlyList<string>>> RegenerateRecoveryCodesAsync(
        Guid userId, string code, CancellationToken cancellationToken)
    {
        var user = await userManager.FindByIdAsync(userId.ToString());
        if (user is null)
        {
            return UserNotFound;
        }

        if (!await userManager.GetTwoFactorEnabledAsync(user))
        {
            return NotEnabled;
        }

        if (!await VerifySecondFactorWithLockoutAsync(user, () => VerifyTotpOrRecoveryAsync(user, code)))
        {
            return InvalidCodeUnauthorized;
        }

        var codes = await userManager.GenerateNewTwoFactorRecoveryCodesAsync(user, RecoveryCodeCount);
        return (codes ?? []).ToList();
    }

    public async Task<ErrorOr<Guid>> VerifyForLoginAsync(
        Guid userId, string code, bool isRecoveryCode, CancellationToken cancellationToken)
    {
        var user = await userManager.FindByIdAsync(userId.ToString());
        if (user is null)
        {
            return InvalidCodeUnauthorized;
        }

        var verified = await VerifySecondFactorWithLockoutAsync(
            user,
            () => isRecoveryCode ? RedeemRecoveryAsync(user, code) : VerifyTotpAsync(user, code));

        return verified ? user.Id : InvalidCodeUnauthorized;
    }

    /// <summary>
    /// 統一的第二因素驗證 + lockout 維護，供登入第二階段與 disable／regenerate 共用，行為一致：
    /// 帳號已鎖定 → <c>false</c>；驗證失敗 → <see cref="UserManager{TUser}.AccessFailedAsync"/> 計入鎖定後 <c>false</c>；
    /// 驗證成功 → 清除先前累積的失敗次數（僅在有累積時才寫入）後 <c>true</c>。
    /// </summary>
    private async Task<bool> VerifySecondFactorWithLockoutAsync(AppUser user, Func<Task<bool>> verify)
    {
        if (await userManager.IsLockedOutAsync(user))
        {
            return false;
        }

        if (!await verify())
        {
            await userManager.AccessFailedAsync(user); // 第二因素暴力破解計入鎖定
            return false;
        }

        if (await userManager.GetAccessFailedCountAsync(user) > 0)
        {
            await userManager.ResetAccessFailedCountAsync(user);
        }

        return true;
    }

    private async Task<bool> VerifyTotpAsync(AppUser user, string code)
    {
        var provider = userManager.Options.Tokens.AuthenticatorTokenProvider;
        return await userManager.VerifyTwoFactorTokenAsync(user, provider, NormalizeTotp(code));
    }

    private async Task<bool> RedeemRecoveryAsync(AppUser user, string code)
    {
        var result = await userManager.RedeemTwoFactorRecoveryCodeAsync(user, code.Trim());
        return result.Succeeded;
    }

    private async Task<bool> VerifyTotpOrRecoveryAsync(AppUser user, string code) =>
        await VerifyTotpAsync(user, code) || await RedeemRecoveryAsync(user, code);

    // TOTP code 容錯：移除使用者可能輸入的空格與分隔線（例如 "123 456" / "123-456"）。
    private static string NormalizeTotp(string code) =>
        code.Replace(" ", string.Empty, StringComparison.Ordinal)
            .Replace("-", string.Empty, StringComparison.Ordinal);

    // 組出 otpauth URI 供驗證器 app 掃描。secret 為 Identity 產生的 base32 共享密鑰（已是 URL-safe）。
    private static string BuildAuthenticatorUri(string email, string unformattedKey) =>
        $"otpauth://totp/{Uri.EscapeDataString(AuthenticatorIssuer)}:{Uri.EscapeDataString(email)}"
        + $"?secret={unformattedKey}&issuer={Uri.EscapeDataString(AuthenticatorIssuer)}&digits=6";

    // 把 base32 密鑰每 4 字一組、轉小寫，方便無法掃 QR 時人工輸入。
    private static string FormatKey(string unformattedKey)
    {
        var result = new StringBuilder();
        var index = 0;
        while (index + 4 < unformattedKey.Length)
        {
            result.Append(unformattedKey.AsSpan(index, 4)).Append(' ');
            index += 4;
        }

        if (index < unformattedKey.Length)
        {
            result.Append(unformattedKey.AsSpan(index));
        }

        return result.ToString().ToLowerInvariant();
    }
}
