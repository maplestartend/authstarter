using Asp.Versioning;
using AuthStarter.Api.Common.Api;
using AuthStarter.Api.Common.RateLimiting;
using AuthStarter.Application.Auth.Common;
using AuthStarter.Application.Auth.ExternalLogin;
using AuthStarter.Application.Common.Messaging;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Google;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace AuthStarter.Api.Controllers;

/// <summary>
/// 外部身分提供者（Google OIDC）登入端點。<strong>選配、config-gated</strong>：未設定 Google client 即不註冊 scheme，
/// 兩個端點皆回 404（功能關閉）。流程：<c>GET google/start</c> 導向 Google 同意畫面 → Google 導回
/// <c>GET google/callback</c> → 委派 <see cref="ExternalLoginCommand"/>（handler 經 port 讀出暫存於 external cookie 的外部身分、
/// 做 find-or-create + 簽發我們的權杖）。<strong>自簽我們的 JWT、不種 Identity 登入 cookie</strong>。
///
/// <para>
/// 薄 controller——所有 Application 互動皆經 <see cref="ISender"/>（與其餘 controller 一致）；僅另注入
/// <see cref="IAuthenticationSchemeProvider"/> 做 config-gating（HTTP/auth 基礎服務，非 Application port）。
/// 與密碼登入一致：已啟用 2FA 的帳號回 <c>requiresTwoFactor=true</c> + MFA 暫時權杖（需再呼叫 <c>login/2fa</c>）。
/// callback 直接回 JSON <see cref="LoginResponse"/>——與 M7「權杖走 response body」的決策一致；正式 SPA 的安全交付
/// （一次性 code／BFF cookie）見 README/M13。所有端點匿名並套 <c>auth</c> 限流。
/// </para>
/// </summary>
[ApiController]
[ApiVersion("1.0")]
[AllowAnonymous]
[Route("api/v{version:apiVersion}/auth/external")]
[EnableRateLimiting(AuthRateLimitOptions.PolicyName)]
[Produces("application/json")]
public sealed class ExternalAuthController(
    ISender sender,
    IAuthenticationSchemeProvider schemeProvider) : ApiControllerBase
{
    // OAuth 中介層（/signin-google）失敗時的優雅落地點：見 GoogleAuthenticationServiceCollectionExtensions 的
    // OnRemoteFailure / AccessDeniedPath。失敗會被導回此 callback（屆時無 external cookie → 回通用 401）。
    internal const string GoogleCallbackPath = "/api/v1/auth/external/google/callback";

    /// <summary>發起 Google 登入：導向 Google 同意畫面，回呼導回本服務 callback。Google 未設定時回 404。</summary>
    [HttpGet("google/start")]
    [ProducesResponseType(StatusCodes.Status302Found)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> GoogleStart()
    {
        if (!await IsGoogleEnabledAsync())
        {
            return NotFound();
        }

        // 回呼導回我們的 callback；OAuth handler 會在交換完授權碼、把外部身分簽進 external cookie 後導向此處。
        var redirectUri = Url.Action(nameof(GoogleCallback)) ?? GoogleCallbackPath;
        return Challenge(new AuthenticationProperties { RedirectUri = redirectUri }, GoogleDefaults.AuthenticationScheme);
    }

    /// <summary>
    /// Google 回呼：讀出外部身分 → find-or-create + 簽發權杖。未啟用 2FA 回一對權杖；已啟用 2FA 回 MFA 挑戰。
    /// 無進行中的外部登入（未先走 start／cookie 過期）回通用 401。並發競態未收斂回 409。Google 未設定時回 404。
    /// </summary>
    [HttpGet("google/callback")]
    [ProducesResponseType<LoginResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> GoogleCallback(CancellationToken cancellationToken)
    {
        if (!await IsGoogleEnabledAsync())
        {
            return NotFound();
        }

        var result = await sender.Send(new ExternalLoginCommand(), cancellationToken);
        return result.Match<IActionResult>(response => Ok(response), errors => Problem(errors));
    }

    // config-gated：Google scheme 有註冊才算啟用（未設定 client id/secret 即不註冊）。
    private async Task<bool> IsGoogleEnabledAsync() =>
        await schemeProvider.GetSchemeAsync(GoogleDefaults.AuthenticationScheme) is not null;
}
