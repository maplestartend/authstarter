using AuthStarter.Application.Common.Messaging;
using ErrorOr;

namespace AuthStarter.Application.Auth.Logout;

/// <summary>
/// 登出：撤銷指定的 refresh token，使其即時失效。冪等——找不到或已撤銷皆視為成功。
/// </summary>
/// <param name="RefreshToken">要撤銷的不透明 refresh token（base64url）。</param>
public sealed record LogoutCommand(string RefreshToken) : IRequest<ErrorOr<Success>>;
