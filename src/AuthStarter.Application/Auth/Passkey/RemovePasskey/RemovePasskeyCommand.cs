using AuthStarter.Application.Common.Messaging;
using ErrorOr;

namespace AuthStarter.Application.Auth.Passkey.RemovePasskey;

/// <summary>
/// 【已登入】移除一把 passkey（冪等）。<see cref="UserId"/> 由 controller 從存取權杖填入、<see cref="CredentialId"/> 取自路由。
/// </summary>
/// <param name="UserId">使用者（取自存取權杖的 <c>sub</c>）。</param>
/// <param name="CredentialId">要移除的 passkey credential 識別碼（base64url，取自路由）。</param>
public sealed record RemovePasskeyCommand(Guid UserId, string CredentialId) : IRequest<ErrorOr<Success>>;
