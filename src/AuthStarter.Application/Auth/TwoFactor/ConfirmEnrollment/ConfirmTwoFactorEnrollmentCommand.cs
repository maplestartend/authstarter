using AuthStarter.Application.Auth.TwoFactor.Common;
using AuthStarter.Application.Common.Messaging;
using ErrorOr;

namespace AuthStarter.Application.Auth.TwoFactor.ConfirmEnrollment;

/// <summary>
/// 確認並啟用 2FA（已驗證使用者）：以驗證器 app 產生的 TOTP code 驗證共享密鑰，成功則啟用並回傳一次性 recovery codes。
/// <see cref="UserId"/> 由 controller 從已驗證的權杖填入；<see cref="Code"/> 取自請求主體。
/// </summary>
/// <param name="UserId">使用者（取自存取權杖的 <c>sub</c>）。</param>
/// <param name="Code">驗證器 app 當下產生的 TOTP code。</param>
public sealed record ConfirmTwoFactorEnrollmentCommand(Guid UserId, string Code)
    : IRequest<ErrorOr<RecoveryCodesResponse>>;
