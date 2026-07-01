using AuthStarter.Application.Auth.TwoFactor.Common;
using AuthStarter.Application.Common.Messaging;
using ErrorOr;

namespace AuthStarter.Application.Auth.TwoFactor.RegenerateRecoveryCodes;

/// <summary>
/// 重新產生一組 recovery codes（已驗證使用者，舊的全數作廢）。需 2FA 已啟用且提供有效的 TOTP／recovery code。
/// <see cref="UserId"/> 由 controller 從已驗證的權杖填入；<see cref="Code"/> 取自請求主體。
/// </summary>
/// <param name="UserId">使用者（取自存取權杖的 <c>sub</c>）。</param>
/// <param name="Code">有效的 TOTP code 或 recovery code。</param>
public sealed record RegenerateRecoveryCodesCommand(Guid UserId, string Code)
    : IRequest<ErrorOr<RecoveryCodesResponse>>;
