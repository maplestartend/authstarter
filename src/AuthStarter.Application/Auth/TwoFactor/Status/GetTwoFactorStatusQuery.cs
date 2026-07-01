using AuthStarter.Application.Common.Interfaces;
using AuthStarter.Application.Common.Messaging;
using ErrorOr;

namespace AuthStarter.Application.Auth.TwoFactor.Status;

/// <summary>
/// 查詢 2FA 狀態（已驗證使用者）：是否啟用、剩餘 recovery code 數。
/// <see cref="UserId"/> 由 controller 從已驗證的權杖填入。
/// </summary>
/// <param name="UserId">使用者（取自存取權杖的 <c>sub</c>）。</param>
public sealed record GetTwoFactorStatusQuery(Guid UserId) : IRequest<ErrorOr<TwoFactorStatus>>;
