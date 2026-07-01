using AuthStarter.Application.Common.Messaging;
using ErrorOr;

namespace AuthStarter.Application.Auth.ConfirmEmail;

/// <summary>
/// 確認信箱：以信件連結帶回的 userId + token 完成驗證。成功回 <see cref="Success"/>；
/// token 無效／過期或帳號不存在一律回相同的通用錯誤（不區分原因以防列舉）。
/// </summary>
/// <param name="UserId">帳號主體（取自確認連結）。</param>
/// <param name="Token">不透明、URL-safe 的確認 token（取自確認連結）。</param>
public sealed record ConfirmEmailCommand(Guid UserId, string Token) : IRequest<ErrorOr<Success>>;
