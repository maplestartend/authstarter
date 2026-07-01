using Asp.Versioning;
using AuthStarter.Api.Common.Api;
using AuthStarter.Api.Common.RateLimiting;
using AuthStarter.Application.Auth.Common;
using AuthStarter.Application.Auth.Passkey.Common;
using AuthStarter.Application.Auth.Passkey.ListPasskeys;
using AuthStarter.Application.Auth.Passkey.LoginBegin;
using AuthStarter.Application.Auth.Passkey.LoginComplete;
using AuthStarter.Application.Auth.Passkey.RegisterBegin;
using AuthStarter.Application.Auth.Passkey.RegisterComplete;
using AuthStarter.Application.Auth.Passkey.RemovePasskey;
using AuthStarter.Application.Auth.Passkey.RenamePasskey;
using AuthStarter.Application.Common.Messaging;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace AuthStarter.Api.Controllers;

/// <summary>
/// Passkey/WebAuthn 端點。註冊與管理（begin/complete/列表/改名/移除）<strong>需登入</strong>（<c>[Authorize]</c>）；
/// passwordless 登入（login begin/complete）為<strong>匿名</strong>。薄 controller——委派 Application handler。
/// begin 端點回傳 WebAuthn options JSON 供前端 <c>navigator.credentials.*</c>；complete 端點提交瀏覽器產生的 credential JSON。
/// 與 M8b 一致：已登入端點的 userId <strong>一律取自存取權杖</strong>（<c>GetUserId()</c>），帶 body 者以 <c>with</c> 覆寫，
/// 防越權。login/complete 驗證通過即自簽我們的 JWT（passkey 為強認證，不再走 2FA）。
/// </summary>
[ApiController]
[ApiVersion("1.0")]
[Authorize]
[Route("api/v{version:apiVersion}/auth/passkeys")]
[EnableRateLimiting(AuthRateLimitOptions.PolicyName)]
[Produces("application/json")]
public sealed class PasskeyController(ISender sender) : ApiControllerBase
{
    /// <summary>【已登入】開始註冊 passkey：回傳 WebAuthn creation options（JSON）。</summary>
    [HttpPost("register/begin")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> RegisterBegin(CancellationToken cancellationToken)
    {
        var result = await sender.Send(new BeginPasskeyRegistrationCommand(GetUserId()), cancellationToken);
        return result.Match<IActionResult>(
            optionsJson => Content(optionsJson, "application/json"),
            errors => Problem(errors));
    }

    /// <summary>【已登入】完成註冊 passkey：提交 attestation credential JSON（可選命名）。</summary>
    [HttpPost("register/complete")]
    [ProducesResponseType<MessageResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> RegisterComplete(
        [FromBody] CompletePasskeyRegistrationCommand command, CancellationToken cancellationToken)
    {
        var result = await sender.Send(command with { UserId = GetUserId() }, cancellationToken);
        return result.Match<IActionResult>(
            _ => Ok(new MessageResponse("Passkey registered.")),
            errors => Problem(errors));
    }

    /// <summary>【匿名】開始 passkey 登入：回傳 WebAuthn request options（JSON）。反列舉——未知 email 也回有效 options。</summary>
    [AllowAnonymous]
    [HttpPost("login/begin")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<IActionResult> LoginBegin(
        [FromBody] BeginPasskeyLoginCommand command, CancellationToken cancellationToken)
    {
        var optionsJson = await sender.Send(command, cancellationToken);
        return Content(optionsJson, "application/json");
    }

    /// <summary>【匿名】完成 passkey 登入：提交 assertion credential JSON，成功換發一對權杖。失敗一律回通用 401。</summary>
    [AllowAnonymous]
    [HttpPost("login/complete")]
    [ProducesResponseType<AuthTokensResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> LoginComplete(
        [FromBody] CompletePasskeyLoginCommand command, CancellationToken cancellationToken)
    {
        var result = await sender.Send(command, cancellationToken);
        return result.Match<IActionResult>(tokens => Ok(tokens), errors => Problem(errors));
    }

    /// <summary>【已登入】列出目前使用者已註冊的 passkeys。</summary>
    [HttpGet]
    [ProducesResponseType<PasskeyListResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> List(CancellationToken cancellationToken)
    {
        var response = await sender.Send(new ListPasskeysQuery(GetUserId()), cancellationToken);
        return Ok(response);
    }

    /// <summary>【已登入】重新命名一把 passkey（credentialId 取自路由）。</summary>
    [HttpPut("{credentialId}/name")]
    [ProducesResponseType<MessageResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Rename(
        string credentialId, [FromBody] RenamePasskeyCommand command, CancellationToken cancellationToken)
    {
        var result = await sender.Send(
            command with { UserId = GetUserId(), CredentialId = credentialId }, cancellationToken);
        return result.Match<IActionResult>(
            _ => Ok(new MessageResponse("Passkey renamed.")),
            errors => Problem(errors));
    }

    /// <summary>【已登入】移除一把 passkey（冪等；credentialId 取自路由）。</summary>
    [HttpDelete("{credentialId}")]
    [ProducesResponseType<MessageResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Remove(string credentialId, CancellationToken cancellationToken)
    {
        var result = await sender.Send(new RemovePasskeyCommand(GetUserId(), credentialId), cancellationToken);
        return result.Match<IActionResult>(
            _ => Ok(new MessageResponse("Passkey removed.")),
            errors => Problem(errors));
    }
}
