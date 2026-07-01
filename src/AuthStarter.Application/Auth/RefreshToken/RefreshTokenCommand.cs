using AuthStarter.Application.Auth.Common;
using AuthStarter.Application.Common.Messaging;
using ErrorOr;

namespace AuthStarter.Application.Auth.RefreshToken;

/// <summary>
/// 以一枚有效的 refresh token 換發新的一對權杖（輪替）。重用已撤銷的 token 會觸發整個 family 撤銷
/// （重用偵測），回傳通用未授權錯誤。此端點未驗證 access token、並受限流保護。
/// </summary>
/// <param name="RefreshToken">先前發出的不透明 refresh token（base64url）。</param>
public sealed record RefreshTokenCommand(string RefreshToken) : IRequest<ErrorOr<AuthTokensResponse>>;
