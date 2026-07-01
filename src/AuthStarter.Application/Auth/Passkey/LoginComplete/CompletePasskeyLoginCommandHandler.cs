using AuthStarter.Application.Auth.Common;
using AuthStarter.Application.Common.Interfaces;
using AuthStarter.Application.Common.Messaging;
using ErrorOr;

namespace AuthStarter.Application.Auth.Passkey.LoginComplete;

/// <summary>
/// passkey 登入協調者：以 <see cref="IPasskeyService.CompleteLoginAsync"/> 驗證 assertion（取回 userId），通過後
/// 簽發一對權杖——與密碼／2FA 登入相同的 access JWT + 新譜系 refresh token。驗證失敗則回傳其通用未授權錯誤，
/// <em>不</em>簽發任何權杖。passkey 即完整認證，不再走 2FA 第二階段。
/// </summary>
internal sealed class CompletePasskeyLoginCommandHandler(
    IPasskeyService passkeyService,
    IIdentityService identityService,
    IJwtTokenService jwtTokenService,
    IRefreshTokenService refreshTokenService) : IRequestHandler<CompletePasskeyLoginCommand, ErrorOr<AuthTokensResponse>>
{
    public async Task<ErrorOr<AuthTokensResponse>> Handle(
        CompletePasskeyLoginCommand request, CancellationToken cancellationToken)
    {
        var assertion = await passkeyService.CompleteLoginAsync(request.CredentialJson, cancellationToken);
        if (assertion.IsError)
        {
            return assertion.Errors;
        }

        var userId = assertion.Value;
        var roles = await identityService.GetRolesAsync(userId, cancellationToken);
        var accessToken = jwtTokenService.CreateAccessToken(userId, roles);
        var refreshToken = await refreshTokenService.IssueAsync(userId, cancellationToken);

        return new AuthTokensResponse(
            accessToken.Value,
            accessToken.ExpiresAt,
            refreshToken.Token,
            refreshToken.ExpiresAt);
    }
}
