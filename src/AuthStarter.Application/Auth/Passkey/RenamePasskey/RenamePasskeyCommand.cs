using AuthStarter.Application.Common.Messaging;
using ErrorOr;

namespace AuthStarter.Application.Auth.Passkey.RenamePasskey;

/// <summary>
/// 【已登入】重新命名一把 passkey。<see cref="UserId"/> 由 controller 從存取權杖填入、<see cref="CredentialId"/> 取自路由，
/// <see cref="Name"/> 取自請求主體。
/// </summary>
/// <param name="UserId">使用者（取自存取權杖的 <c>sub</c>）。</param>
/// <param name="CredentialId">要改名的 passkey credential 識別碼（base64url，取自路由）。</param>
/// <param name="Name">新名稱。</param>
public sealed record RenamePasskeyCommand(Guid UserId, string CredentialId, string Name) : IRequest<ErrorOr<Success>>;
