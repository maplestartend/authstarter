using AuthStarter.Application.Common.Interfaces;
using AuthStarter.Application.Common.Messaging;
using ErrorOr;

namespace AuthStarter.Application.Auth.Logout;

/// <summary>
/// 登出：委派 <see cref="IRefreshTokenService"/> 撤銷該 refresh token。冪等——即使 token 無效或已撤銷，
/// 也回傳成功，避免洩漏 token 的存在與否，並讓用戶端能安全重試。
/// </summary>
internal sealed class LogoutCommandHandler(IRefreshTokenService refreshTokenService)
    : IRequestHandler<LogoutCommand, ErrorOr<Success>>
{
    public async Task<ErrorOr<Success>> Handle(LogoutCommand request, CancellationToken cancellationToken)
    {
        await refreshTokenService.RevokeAsync(request.RefreshToken, cancellationToken);
        return Result.Success;
    }
}
