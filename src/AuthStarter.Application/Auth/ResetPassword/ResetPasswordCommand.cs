using AuthStarter.Application.Common.Messaging;
using ErrorOr;

namespace AuthStarter.Application.Auth.ResetPassword;

/// <summary>
/// 以重設連結帶回的 token 設定新密碼。成功後該帳號所有既存的 refresh token 都會被撤銷（強制重新登入）。
/// token 無效／過期或帳號不存在一律回相同的通用錯誤（防列舉）；新密碼不符複雜度則回對應的驗證錯誤。
/// </summary>
/// <param name="Email">帳號信箱（取自重設連結）。</param>
/// <param name="Token">不透明、URL-safe 的重設 token（取自重設連結）。</param>
/// <param name="NewPassword">新的明文密碼；以自訂的 Argon2id 雜湊器雜湊後儲存。</param>
public sealed record ResetPasswordCommand(string Email, string Token, string NewPassword) : IRequest<ErrorOr<Success>>;
