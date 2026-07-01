using Asp.Versioning;
using AuthStarter.Api.Common.Api;
using AuthStarter.Api.Common.RateLimiting;
using AuthStarter.Application.Auth.Common;
using AuthStarter.Application.Auth.TwoFactor.Common;
using AuthStarter.Application.Auth.TwoFactor.ConfirmEnrollment;
using AuthStarter.Application.Auth.TwoFactor.Disable;
using AuthStarter.Application.Auth.TwoFactor.RegenerateRecoveryCodes;
using AuthStarter.Application.Auth.TwoFactor.StartEnrollment;
using AuthStarter.Application.Auth.TwoFactor.Status;
using AuthStarter.Application.Common.Interfaces;
using AuthStarter.Application.Common.Messaging;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace AuthStarter.Api.Controllers;

/// <summary>
/// TOTP 兩步驟驗證（2FA）的管理端點，全部<strong>需登入</strong>（<c>[Authorize]</c>）。薄 controller——把請求委派給
/// Application handler。<strong>userId 一律取自存取權杖（<c>sub</c>），絕不採信請求主體</strong>：帶 body 的端點先讓
/// <c>ValidationFilter</c> 驗證 body 的 <c>Code</c>，再以 <c>with</c> 用權杖中的 userId 覆寫 command 的 UserId，
/// 杜絕「指定他人 userId」的越權。沿用 <c>auth</c> 限流原則緩解第二因素的線上暴力破解。
/// </summary>
[ApiController]
[ApiVersion("1.0")]
[Authorize]
[Route("api/v{version:apiVersion}/auth/2fa")]
[EnableRateLimiting(AuthRateLimitOptions.PolicyName)]
[Produces("application/json")]
public sealed class TwoFactorController(ISender sender) : ApiControllerBase
{
    /// <summary>查詢目前使用者的 2FA 狀態（是否啟用、剩餘 recovery code 數）。</summary>
    [HttpGet("status")]
    [ProducesResponseType<TwoFactorStatus>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Status(CancellationToken cancellationToken)
    {
        var result = await sender.Send(new GetTwoFactorStatusQuery(GetUserId()), cancellationToken);
        return result.Match<IActionResult>(status => Ok(status), errors => Problem(errors));
    }

    /// <summary>開始 2FA 設定：取得共享密鑰與 otpauth URI（尚未啟用，需再確認）。已啟用回 409。</summary>
    [HttpPost("enroll")]
    [ProducesResponseType<TwoFactorEnrollment>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Enroll(CancellationToken cancellationToken)
    {
        var result = await sender.Send(new StartTwoFactorEnrollmentCommand(GetUserId()), cancellationToken);
        return result.Match<IActionResult>(enrollment => Ok(enrollment), errors => Problem(errors));
    }

    /// <summary>以驗證器 app 的 TOTP code 確認並啟用 2FA；成功回傳一次性 recovery codes。</summary>
    [HttpPost("enroll/confirm")]
    [ProducesResponseType<RecoveryCodesResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> ConfirmEnroll(
        [FromBody] ConfirmTwoFactorEnrollmentCommand command, CancellationToken cancellationToken)
    {
        var result = await sender.Send(command with { UserId = GetUserId() }, cancellationToken);
        return result.Match<IActionResult>(codes => Ok(codes), errors => Problem(errors));
    }

    /// <summary>停用 2FA：需提供有效的 TOTP 或 recovery code。原本未啟用則冪等回成功（仍須帶非空 code，但不驗其正確性）。</summary>
    [HttpPost("disable")]
    [ProducesResponseType<MessageResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Disable(
        [FromBody] DisableTwoFactorCommand command, CancellationToken cancellationToken)
    {
        var result = await sender.Send(command with { UserId = GetUserId() }, cancellationToken);
        return result.Match<IActionResult>(
            _ => Ok(new MessageResponse("Two-factor authentication has been disabled.")),
            errors => Problem(errors));
    }

    /// <summary>重新產生 recovery codes（舊的全數作廢）：需 2FA 已啟用且提供有效的 TOTP／recovery code。</summary>
    [HttpPost("recovery-codes")]
    [ProducesResponseType<RecoveryCodesResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> RegenerateRecoveryCodes(
        [FromBody] RegenerateRecoveryCodesCommand command, CancellationToken cancellationToken)
    {
        var result = await sender.Send(command with { UserId = GetUserId() }, cancellationToken);
        return result.Match<IActionResult>(codes => Ok(codes), errors => Problem(errors));
    }
}
