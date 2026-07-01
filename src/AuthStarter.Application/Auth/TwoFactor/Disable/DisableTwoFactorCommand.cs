using AuthStarter.Application.Common.Messaging;
using ErrorOr;

namespace AuthStarter.Application.Auth.TwoFactor.Disable;

/// <summary>
/// 停用 2FA（已驗證使用者）：需提供有效的 TOTP 或 recovery code 以證明持有第二因素。
/// <see cref="UserId"/> 由 controller 從已驗證的權杖填入；<see cref="Code"/> 取自請求主體。
/// </summary>
/// <param name="UserId">使用者（取自存取權杖的 <c>sub</c>）。</param>
/// <param name="Code">有效的 TOTP code 或 recovery code。</param>
public sealed record DisableTwoFactorCommand(Guid UserId, string Code) : IRequest<ErrorOr<Success>>;
