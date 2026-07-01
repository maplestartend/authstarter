using AuthStarter.Application.Auth.Common;
using AuthStarter.Application.Common.Interfaces;
using AuthStarter.Application.Common.Messaging;
using ErrorOr;

namespace AuthStarter.Application.Auth.TwoFactor.TwoFactorLogin;

/// <summary>
/// 登入第二階段協調者：先驗證 MFA 暫時權杖（取回 userId），再以 <see cref="ITwoFactorService.VerifyForLoginAsync"/>
/// 驗證第二因素（TOTP 或 recovery code）。兩關皆過才簽發一對權杖——與一般登入相同的 access JWT + 新譜系 refresh token。
/// 任一關失敗皆直接回傳其通用未授權錯誤，<em>不</em>簽發任何權杖。
/// </summary>
internal sealed class TwoFactorLoginCommandHandler(
    IJwtTokenService jwtTokenService,
    ITwoFactorService twoFactorService,
    IIdentityService identityService,
    IRefreshTokenService refreshTokenService) : IRequestHandler<TwoFactorLoginCommand, ErrorOr<AuthTokensResponse>>
{
    public async Task<ErrorOr<AuthTokensResponse>> Handle(
        TwoFactorLoginCommand request, CancellationToken cancellationToken)
    {
        var tokenResult = await jwtTokenService.ValidateTwoFactorTokenAsync(request.MfaToken);
        if (tokenResult.IsError)
        {
            return tokenResult.Errors;
        }

        var verifyResult = await twoFactorService.VerifyForLoginAsync(
            tokenResult.Value, request.Code, request.IsRecoveryCode, cancellationToken);
        if (verifyResult.IsError)
        {
            return verifyResult.Errors;
        }

        var userId = verifyResult.Value;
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
