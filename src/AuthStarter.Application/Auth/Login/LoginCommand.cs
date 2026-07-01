using AuthStarter.Application.Auth.Common;
using AuthStarter.Application.Common.Messaging;
using ErrorOr;

namespace AuthStarter.Application.Auth.Login;

/// <summary>
/// 以 email + 密碼登入（第一階段）。未啟用 2FA 者直接回一對權杖；已啟用 2FA 者回 MFA 暫時權杖挑戰
/// （見 <see cref="LoginResponse"/>）。任何憑證失敗一律回傳通用的未授權錯誤（防列舉）。
/// </summary>
/// <param name="Email">登入用電子郵件。</param>
/// <param name="Password">明文密碼。</param>
public sealed record LoginCommand(string Email, string Password) : IRequest<ErrorOr<LoginResponse>>;
