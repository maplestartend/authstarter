using AuthStarter.Application.Auth.Common;
using AuthStarter.Application.Common.Messaging;
using ErrorOr;

namespace AuthStarter.Application.Auth.TwoFactor.TwoFactorLogin;

/// <summary>
/// 登入第二階段：以第一階段拿到的 MFA 暫時權杖 + 第二因素 code 完成登入，換取一對權杖。
/// 匿名端點（MFA 權杖本身即證明已通過密碼）。任何失敗一律回通用未授權。
/// </summary>
/// <param name="MfaToken">登入第一階段回傳的短命 MFA 暫時權杖。</param>
/// <param name="Code">TOTP code 或 recovery code。</param>
/// <param name="IsRecoveryCode">為 <c>true</c> 時 <see cref="Code"/> 視為 recovery code（遺失驗證器時的備援）。</param>
public sealed record TwoFactorLoginCommand(string MfaToken, string Code, bool IsRecoveryCode = false)
    : IRequest<ErrorOr<AuthTokensResponse>>;
