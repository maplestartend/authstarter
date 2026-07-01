using ErrorOr;

namespace AuthStarter.Application.Common.Interfaces;

/// <summary>
/// TOTP 兩步驟驗證（2FA）的 port：包住 ASP.NET Core Identity 的 authenticator-key／recovery-code／
/// <c>TwoFactorEnabled</c> 等底層操作，讓 <c>Microsoft.AspNetCore.Identity</c> 不滲入 Application。
/// 註冊為 Scoped（相依 scoped 的 <c>UserManager</c>）。共享密鑰（TOTP secret）與 recovery codes 都存在
/// Identity 既有的資料表（<c>AspNetUserTokens</c> / <c>AspNetUsers.TwoFactorEnabled</c>），故無需額外 migration。
/// </summary>
public interface ITwoFactorService
{
    /// <summary>查詢某使用者是否已啟用 2FA（登入第一階段用以決定是否要求第二因素）。找不到使用者視為未啟用。</summary>
    Task<bool> IsEnabledAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>查詢 2FA 狀態（是否啟用、剩餘 recovery code 數）。找不到使用者回 <see cref="ErrorType.NotFound"/>。</summary>
    Task<ErrorOr<TwoFactorStatus>> GetStatusAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>
    /// 開始 2FA 設定：產生一把<strong>全新</strong>的 authenticator 共享密鑰並回傳（含可生 QR 的 otpauth URI）。
    /// 此時尚<em>未</em>啟用 2FA——使用者必須先以驗證器 app 產的 code 呼叫 <see cref="ConfirmEnrollmentAsync"/> 才會啟用。
    /// 已啟用者回 <see cref="ErrorType.Conflict"/>（避免重置正在使用的密鑰把自己鎖在外面）。
    /// </summary>
    Task<ErrorOr<TwoFactorEnrollment>> StartEnrollmentAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>
    /// 確認並啟用 2FA：以驗證器 app 產生的 TOTP code 驗證共享密鑰正確後，啟用 2FA 並產生一組 recovery codes
    /// （<strong>僅此一次</strong>回傳，請使用者妥善保存）。code 不正確回 <see cref="ErrorType.Validation"/>。
    /// </summary>
    Task<ErrorOr<IReadOnlyList<string>>> ConfirmEnrollmentAsync(Guid userId, string code, CancellationToken cancellationToken);

    /// <summary>
    /// 停用 2FA。需提供有效的 TOTP code 或 recovery code 以證明持有第二因素（防止僅憑被竊的 access token 就關閉 2FA）。
    /// 停用同時作廢舊的共享密鑰。原本就未啟用則視為成功（冪等）——此情形下 API 仍要求 <c>code</c> 欄位非空
    /// （由驗證器在邊界把關），但不會驗證其正確性。
    /// </summary>
    Task<ErrorOr<Success>> DisableAsync(Guid userId, string code, CancellationToken cancellationToken);

    /// <summary>
    /// 重新產生一組 recovery codes（舊的全數作廢）。需 2FA 已啟用且提供有效的 TOTP／recovery code。
    /// </summary>
    Task<ErrorOr<IReadOnlyList<string>>> RegenerateRecoveryCodesAsync(Guid userId, string code, CancellationToken cancellationToken);

    /// <summary>
    /// 登入第二階段：驗證 TOTP code 或 recovery code。成功回傳 userId（供簽發 access／refresh）；
    /// 失敗累計帳號失敗次數（達門檻即鎖定）並回 <see cref="ErrorType.Unauthorized"/>（通用 <c>two_factor.invalid_code</c>）。
    /// </summary>
    Task<ErrorOr<Guid>> VerifyForLoginAsync(Guid userId, string code, bool isRecoveryCode, CancellationToken cancellationToken);
}

/// <summary>2FA 設定資料：格式化過、便於人工輸入的共享密鑰，以及給驗證器 app 掃描的 otpauth URI。</summary>
/// <param name="SharedKey">格式化（每 4 字一組、小寫）的 TOTP 共享密鑰，供無法掃 QR 時手動輸入。</param>
/// <param name="AuthenticatorUri">otpauth://totp/... URI，可直接編成 QR code 供驗證器 app 掃描。</param>
public sealed record TwoFactorEnrollment(string SharedKey, string AuthenticatorUri);

/// <summary>2FA 狀態：是否已啟用、尚有幾組未使用的 recovery code。</summary>
/// <param name="IsEnabled">是否已啟用 2FA。</param>
/// <param name="RemainingRecoveryCodes">剩餘可用的 recovery code 數量。</param>
public sealed record TwoFactorStatus(bool IsEnabled, int RemainingRecoveryCodes);
