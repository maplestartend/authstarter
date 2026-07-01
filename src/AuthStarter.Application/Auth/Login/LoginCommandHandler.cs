using AuthStarter.Application.Auth.Common;
using AuthStarter.Application.Common.Interfaces;
using AuthStarter.Application.Common.Messaging;
using ErrorOr;

namespace AuthStarter.Application.Auth.Login;

/// <summary>
/// 登入流程的協調者（第一階段）：先委派 <see cref="IIdentityService"/> 驗證憑證（含帳號鎖定、信箱確認與透明重雜湊）。
/// 憑證有效後，若該帳號<strong>已啟用 2FA</strong>，則<em>不</em>簽發權杖，改回傳一枚短命的 MFA 暫時權杖挑戰
/// （由用戶端再以第二因素 code 呼叫 <c>login/2fa</c> 換取權杖）；否則直接簽發一對權杖——短期 access JWT
/// （<see cref="IJwtTokenService"/>）與高熵不透明 refresh token（<see cref="IRefreshTokenService"/>，新譜系 family）。
/// 憑證驗證失敗則直接回傳其通用錯誤，<em>不</em>簽發任何權杖。
/// </summary>
internal sealed class LoginCommandHandler(
    IIdentityService identityService,
    ITwoFactorService twoFactorService,
    IJwtTokenService jwtTokenService,
    IRefreshTokenService refreshTokenService) : IRequestHandler<LoginCommand, ErrorOr<LoginResponse>>
{
    public async Task<ErrorOr<LoginResponse>> Handle(LoginCommand request, CancellationToken cancellationToken)
    {
        var authResult = await identityService.ValidateCredentialsAsync(request.Email, request.Password, cancellationToken);
        if (authResult.IsError)
        {
            return authResult.Errors;
        }

        var user = authResult.Value;

        // 已啟用 2FA：第一階段只回 MFA 暫時權杖挑戰，待第二因素驗證通過才簽發真正的權杖。
        if (await twoFactorService.IsEnabledAsync(user.UserId, cancellationToken))
        {
            var mfaToken = jwtTokenService.CreateTwoFactorToken(user.UserId);
            return new LoginResponse(
                RequiresTwoFactor: true,
                TwoFactor: new TwoFactorChallenge(mfaToken.Value, mfaToken.ExpiresAt));
        }

        var accessToken = jwtTokenService.CreateAccessToken(user.UserId, user.Roles);
        var refreshToken = await refreshTokenService.IssueAsync(user.UserId, cancellationToken);

        return new LoginResponse(
            RequiresTwoFactor: false,
            Tokens: new AuthTokensResponse(
                accessToken.Value,
                accessToken.ExpiresAt,
                refreshToken.Token,
                refreshToken.ExpiresAt));
    }
}
