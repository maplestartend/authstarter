using AuthStarter.Application.Common.Messaging;
using ErrorOr;

namespace AuthStarter.Application.Auth.Register;

/// <summary>
/// 註冊新帳號。回傳 <see cref="Success"/>；為防帳號列舉，信箱已存在時也回傳成功（由 handler 統一處理）。
/// </summary>
/// <param name="Email">登入用的電子郵件（會作為帳號與使用者名稱）。</param>
/// <param name="Password">明文密碼；以自訂的 Argon2id 雜湊器雜湊後儲存，絕不存明文。</param>
public sealed record RegisterCommand(string Email, string Password) : IRequest<ErrorOr<Success>>;
