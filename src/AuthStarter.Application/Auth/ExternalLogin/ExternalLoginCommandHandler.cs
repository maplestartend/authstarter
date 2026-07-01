using AuthStarter.Application.Auth.Common;
using AuthStarter.Application.Common.Interfaces;
using AuthStarter.Application.Common.Messaging;
using ErrorOr;

namespace AuthStarter.Application.Auth.ExternalLogin;

/// <summary>
/// 外部登入（例如 Google OIDC）的協調者：先從目前請求讀出外部身分（<see cref="IExternalAuthService.ReadExternalLoginAsync"/>，
/// OAuth 回呼後暫存於 external cookie），無進行中流程則回通用未授權。接著把外部身分對應到本地帳號
/// （<see cref="IExternalAuthService.FindOrCreateAsync"/>，含「僅已驗證信箱才連結／建帳」的安全要求）。成功後若該帳號
/// <strong>已啟用 2FA</strong>，則<em>不</em>簽發權杖、改回一枚短命的 MFA 暫時權杖挑戰（用戶端再以第二因素 code 呼叫
/// <c>login/2fa</c>）——與密碼登入一致，避免 Google 登入繞過 2FA；否則直接簽發一對權杖（access JWT + 新譜系 refresh token）。
/// 任一步失敗皆回傳其錯誤，<em>不</em>簽發任何權杖。此流程<strong>自簽我們的 JWT、不種 Identity 登入 cookie</strong>（與 passkey 一致）。
/// </summary>
internal sealed class ExternalLoginCommandHandler(
    IExternalAuthService externalAuthService,
    ITwoFactorService twoFactorService,
    IJwtTokenService jwtTokenService,
    IRefreshTokenService refreshTokenService) : IRequestHandler<ExternalLoginCommand, ErrorOr<LoginResponse>>
{
    // 無進行中外部登入（未先走 start／cookie 缺漏或過期）時的通用未授權（不洩漏細節）。
    private static readonly Error ExternalLoginFailed =
        Error.Unauthorized("external_login.failed", "External sign-in could not be completed.");

    public async Task<ErrorOr<LoginResponse>> Handle(ExternalLoginCommand request, CancellationToken cancellationToken)
    {
        var descriptor = await externalAuthService.ReadExternalLoginAsync(cancellationToken);
        if (descriptor is null)
        {
            return ExternalLoginFailed;
        }

        var userResult = await externalAuthService.FindOrCreateAsync(descriptor, cancellationToken);
        if (userResult.IsError)
        {
            return userResult.Errors;
        }

        var user = userResult.Value;

        // 已啟用 2FA：只回 MFA 暫時權杖挑戰，待第二因素驗證通過才簽發真正的權杖（與密碼登入第一階段相同）。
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
