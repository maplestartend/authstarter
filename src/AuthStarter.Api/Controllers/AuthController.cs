using Asp.Versioning;
using AuthStarter.Api.Common.Api;
using AuthStarter.Api.Common.RateLimiting;
using AuthStarter.Application.Auth.Common;
using AuthStarter.Application.Auth.ConfirmEmail;
using AuthStarter.Application.Auth.ForgotPassword;
using AuthStarter.Application.Auth.Login;
using AuthStarter.Application.Auth.Logout;
using AuthStarter.Application.Auth.Register;
using AuthStarter.Application.Auth.RefreshToken;
using AuthStarter.Application.Auth.ResendConfirmation;
using AuthStarter.Application.Auth.ResetPassword;
using AuthStarter.Application.Auth.TwoFactor.TwoFactorLogin;
using AuthStarter.Application.Common.Messaging;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace AuthStarter.Api.Controllers;

/// <summary>
/// 認證端點：註冊、登入、刷新權杖、登出。薄 controller——僅把請求（即 Application 的 command）透過
/// <see cref="ISender"/> 委派給對應 handler，再把 <c>ErrorOr</c> 結果映射成 HTTP 回應（成功內容或 RFC 9457 problem）。
/// 全部端點皆<strong>匿名</strong>（它們是取得身分的入口）並掛上 <c>auth</c> 限流原則（per-IP 固定時間窗）。
/// API 版本以版本化函式庫（Asp.Versioning）表達：<c>[ApiVersion("1.0")]</c> + URL 區段 <c>api/v{version:apiVersion}</c>
/// （執行期解析為 <c>api/v1/auth</c>）。
/// </summary>
[ApiController]
[ApiVersion("1.0")]
[AllowAnonymous]
[Route("api/v{version:apiVersion}/auth")]
[EnableRateLimiting(AuthRateLimitOptions.PolicyName)]
[Produces("application/json")]
public sealed class AuthController(ISender sender) : ApiControllerBase
{
    // 為防帳號列舉，註冊成功與「信箱已存在」回傳相同的中性訊息（差異由 handler 抹平）。
    private static readonly MessageResponse RegistrationResult =
        new("If the email address is available, we've sent a confirmation link. Please check your inbox.");

    // 重寄確認信：無論信箱是否存在／已確認，皆回相同中性訊息（反列舉）。
    private static readonly MessageResponse ResendConfirmationResult =
        new("If the email address is registered and not yet confirmed, a new confirmation link has been sent.");

    // 忘記密碼：無論信箱是否存在／已確認，皆回相同中性訊息（反列舉）。
    private static readonly MessageResponse ForgotPasswordResult =
        new("If an account exists for that email address, a password reset link has been sent.");

    /// <summary>註冊新帳號。為防列舉，無論信箱是否已存在皆回傳相同的 200 通用訊息。</summary>
    [HttpPost("register")]
    [ProducesResponseType<MessageResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> Register([FromBody] RegisterCommand command, CancellationToken cancellationToken)
    {
        var result = await sender.Send(command, cancellationToken);
        return result.Match<IActionResult>(_ => Ok(RegistrationResult), errors => Problem(errors));
    }

    /// <summary>
    /// 登入（第一階段）。未啟用 2FA 者回 <see cref="LoginResponse"/> 帶一對權杖；已啟用 2FA 者回
    /// <c>requiresTwoFactor=true</c> 與一枚 MFA 暫時權杖，需再呼叫 <c>login/2fa</c>。任何憑證失敗一律回通用 401（防列舉）。
    /// </summary>
    [HttpPost("login")]
    [ProducesResponseType<LoginResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> Login([FromBody] LoginCommand command, CancellationToken cancellationToken)
    {
        var result = await sender.Send(command, cancellationToken);
        return result.Match<IActionResult>(response => Ok(response), errors => Problem(errors));
    }

    /// <summary>登入（第二階段）。以第一階段的 MFA 暫時權杖 + TOTP／recovery code 換取一對權杖。任何失敗一律回通用 401。</summary>
    [HttpPost("login/2fa")]
    [ProducesResponseType<AuthTokensResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> LoginTwoFactor(
        [FromBody] TwoFactorLoginCommand command, CancellationToken cancellationToken)
    {
        var result = await sender.Send(command, cancellationToken);
        return result.Match<IActionResult>(tokens => Ok(tokens), errors => Problem(errors));
    }

    /// <summary>以有效的 refresh token 換發新的一對權杖（輪替）；重用已撤銷者觸發整個 family 撤銷。</summary>
    [HttpPost("refresh")]
    [ProducesResponseType<AuthTokensResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    // 並發輪替（例如 SPA 重複送出）會由 RefreshTokenService 回 refresh_token.conflict → 409。
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> Refresh([FromBody] RefreshTokenCommand command, CancellationToken cancellationToken)
    {
        var result = await sender.Send(command, cancellationToken);
        return result.Match<IActionResult>(tokens => Ok(tokens), errors => Problem(errors));
    }

    /// <summary>登出：撤銷該 refresh token（冪等）。成功回傳 204。</summary>
    [HttpPost("logout")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> Logout([FromBody] LogoutCommand command, CancellationToken cancellationToken)
    {
        var result = await sender.Send(command, cancellationToken);
        return result.Match<IActionResult>(_ => NoContent(), errors => Problem(errors));
    }

    /// <summary>確認信箱：以註冊信中連結帶回的 userId + token 完成驗證。成功回 200；連結無效／過期回 400。</summary>
    [HttpPost("confirm-email")]
    [ProducesResponseType<MessageResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> ConfirmEmail([FromBody] ConfirmEmailCommand command, CancellationToken cancellationToken)
    {
        var result = await sender.Send(command, cancellationToken);
        return result.Match<IActionResult>(
            _ => Ok(new MessageResponse("Your email has been confirmed. You can now sign in.")),
            errors => Problem(errors));
    }

    /// <summary>重寄信箱確認信。為防列舉，無論信箱狀態如何皆回相同的 200 通用訊息。</summary>
    [HttpPost("resend-confirmation")]
    [ProducesResponseType<MessageResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> ResendConfirmation(
        [FromBody] ResendConfirmationCommand command, CancellationToken cancellationToken)
    {
        var result = await sender.Send(command, cancellationToken);
        return result.Match<IActionResult>(_ => Ok(ResendConfirmationResult), errors => Problem(errors));
    }

    /// <summary>發起密碼重設。為防列舉，無論信箱狀態如何皆回相同的 200 通用訊息。</summary>
    [HttpPost("forgot-password")]
    [ProducesResponseType<MessageResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> ForgotPassword(
        [FromBody] ForgotPasswordCommand command, CancellationToken cancellationToken)
    {
        var result = await sender.Send(command, cancellationToken);
        return result.Match<IActionResult>(_ => Ok(ForgotPasswordResult), errors => Problem(errors));
    }

    /// <summary>以重設連結帶回的 token 設定新密碼。成功後該帳號所有 refresh token 失效；連結無效／過期或密碼不合規回 400。</summary>
    [HttpPost("reset-password")]
    [ProducesResponseType<MessageResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> ResetPassword(
        [FromBody] ResetPasswordCommand command, CancellationToken cancellationToken)
    {
        var result = await sender.Send(command, cancellationToken);
        return result.Match<IActionResult>(
            _ => Ok(new MessageResponse("Your password has been reset. You can now sign in with your new password.")),
            errors => Problem(errors));
    }
}
