using AuthStarter.Application.Common.Interfaces;
using AuthStarter.Application.Common.Messaging;
using ErrorOr;

namespace AuthStarter.Application.Auth.TwoFactor.StartEnrollment;

/// <summary>
/// 開始 2FA 設定（已驗證使用者）。產生一把全新的 authenticator 共享密鑰並回傳（含 otpauth URI）；
/// 此時尚未啟用，需再以驗證器 code 確認。<see cref="UserId"/> 由 controller 從已驗證的權杖填入，非來自請求主體。
/// </summary>
/// <param name="UserId">發起設定的使用者（取自存取權杖的 <c>sub</c>）。</param>
public sealed record StartTwoFactorEnrollmentCommand(Guid UserId) : IRequest<ErrorOr<TwoFactorEnrollment>>;
