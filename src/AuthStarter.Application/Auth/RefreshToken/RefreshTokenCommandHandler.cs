using AuthStarter.Application.Auth.Common;
using AuthStarter.Application.Common.Interfaces;
using AuthStarter.Application.Common.Messaging;
using ErrorOr;

namespace AuthStarter.Application.Auth.RefreshToken;

/// <summary>
/// 刷新流程：委派 <see cref="IRefreshTokenService"/> 驗證並輪替 refresh token（含 family 重用偵測）；
/// 輪替成功後依其回傳的 userId 取角色、簽發一枚新的 access JWT，並把<em>輪替後</em>的新 refresh token 一併回傳。
/// 輪替失敗（無效／過期／重用偵測）則直接回傳其錯誤。
/// </summary>
internal sealed class RefreshTokenCommandHandler(
    IRefreshTokenService refreshTokenService,
    IIdentityService identityService,
    IJwtTokenService jwtTokenService) : IRequestHandler<RefreshTokenCommand, ErrorOr<AuthTokensResponse>>
{
    public async Task<ErrorOr<AuthTokensResponse>> Handle(RefreshTokenCommand request, CancellationToken cancellationToken)
    {
        var rotation = await refreshTokenService.RotateAsync(request.RefreshToken, cancellationToken);
        if (rotation.IsError)
        {
            return rotation.Errors;
        }

        var roles = await identityService.GetRolesAsync(rotation.Value.UserId, cancellationToken);
        var accessToken = jwtTokenService.CreateAccessToken(rotation.Value.UserId, roles);

        return new AuthTokensResponse(
            accessToken.Value,
            accessToken.ExpiresAt,
            rotation.Value.Token,
            rotation.Value.ExpiresAt);
    }
}
