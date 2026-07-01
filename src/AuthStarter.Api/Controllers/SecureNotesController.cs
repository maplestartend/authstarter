using Asp.Versioning;
using AuthStarter.Api.Authorization;
using AuthStarter.Api.Common.Api;
using AuthStarter.Application.Common.Messaging;
using AuthStarter.Application.Common.Pagination;
using AuthStarter.Application.SecureNotes.Common;
using AuthStarter.Application.SecureNotes.CreateNote;
using AuthStarter.Application.SecureNotes.GetNote;
using AuthStarter.Application.SecureNotes.ListNotes;
using ErrorOr;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AuthStarter.Api.Controllers;

/// <summary>
/// SecureNotes 範例領域端點，示範 M9 的兩大重點：(1) <strong>欄位級 AES-256-GCM 加密</strong>——筆記內文加密後才靜態落地、
/// 讀取時解密；(2) <strong>resource-based 授權</strong>——「只有擁有者能讀取單篇筆記」這種 roles/claims 表達不了的規則，
/// 由 <see cref="ResourceOwnerAuthorizationHandler"/> 強制。class 級 <c>[Authorize]</c>；薄 controller——業務一律經
/// <see cref="ISender"/>，授權用框架的 <see cref="IAuthorizationService"/>。建立的擁有者、清單的範圍皆取自 access token。
/// </summary>
[ApiController]
[ApiVersion("1.0")]
[Authorize]
[Route("api/v{version:apiVersion}/notes")]
[Produces("application/json")]
public sealed class SecureNotesController(
    ISender sender,
    IAuthorizationService authorizationService) : ApiControllerBase
{
    // 找不到筆記時的通用錯誤。非擁有者與「不存在」共用同一個 404 回應主體，避免用戶端以 body 差異反推存在性
    //（與 GetNoteQueryHandler 內部用的 note.not_found 同 code/title，確保兩條 404 路徑回應一致）。
    private static readonly Error NoteNotFound = Error.NotFound("note.not_found", "Note not found.");
    /// <summary>建立一篇筆記（內文加密儲存）。擁有者取自權杖。回 201 並於 Location 指向該筆記。</summary>
    [HttpPost]
    [ProducesResponseType<CreatedNoteResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Create([FromBody] CreateNoteCommand command, CancellationToken cancellationToken)
    {
        var result = await sender.Send(command with { UserId = GetUserId() }, cancellationToken);
        return result.Match<IActionResult>(
            created => CreatedAtAction(nameof(Get), new { id = created.Id }, created),
            errors => Problem(errors));
    }

    /// <summary>
    /// 取得單篇筆記（內文解密）。以 resource-based 授權確認目前使用者為擁有者；找不到或<strong>非擁有者皆回 404</strong>
    /// （刻意不以 403 區分，避免洩漏筆記是否存在）。
    /// </summary>
    [HttpGet("{id:guid}")]
    [ProducesResponseType<NoteResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Get(Guid id, CancellationToken cancellationToken)
    {
        var result = await sender.Send(new GetNoteQuery(id), cancellationToken);
        if (result.IsError)
        {
            return Problem(result.Errors); // 找不到 → 404（note.not_found）
        }

        // resource-based 授權：非擁有者回與「不存在」完全相同的 404（同一 note.not_found problem+json），
        // 既不洩漏存在性、亦刻意不用 403。
        var authorization = await authorizationService.AuthorizeAsync(
            User, result.Value, AuthorizationPolicies.ResourceOwner);
        return authorization.Succeeded ? Ok(result.Value) : Problem([NoteNotFound]);
    }

    /// <summary>列出目前使用者的筆記（keyset 分頁，依建立時間遞減；回摘要不含內文）。limit 夾在 1..100，預設 20。</summary>
    [HttpGet]
    [ProducesResponseType<KeysetPage<NoteSummary>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> List(
        [FromQuery] string? cursor = null,
        [FromQuery] int limit = 20,
        CancellationToken cancellationToken = default)
    {
        // 分頁筆數夾在合理範圍（friendly clamp，避免無界抓取；游標格式由 handler 解碼把關，無效回 400）。
        var query = new ListNotesQuery(GetUserId(), cursor, Math.Clamp(limit, 1, 100));
        var result = await sender.Send(query, cancellationToken);
        return result.Match<IActionResult>(page => Ok(page), errors => Problem(errors));
    }
}
