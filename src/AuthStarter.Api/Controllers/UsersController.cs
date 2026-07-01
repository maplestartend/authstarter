using Asp.Versioning;
using AuthStarter.Api.Authorization;
using AuthStarter.Api.Common.Api;
using AuthStarter.Application.Common.Messaging;
using AuthStarter.Application.Common.Pagination;
using AuthStarter.Application.Users.Common;
using AuthStarter.Application.Users.GetMyProfile;
using AuthStarter.Application.Users.ListUsers;
using AuthStarter.Application.Users.UpdateProfile;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AuthStarter.Api.Controllers;

/// <summary>
/// 使用者個人資料端點，示範 M9b 的兩大重點：(1) <strong>欄位級 AES-256-GCM 加密的 PII</strong>——全名／出生日期加密後才
/// 靜態落地、讀取時解密（搭配姓名 blind index 讓加密欄仍可被精確查詢）；(2) <strong>以角色為基礎的授權</strong>——管理員
/// 清單以具名原則 <see cref="AuthorizationPolicies.AdminOnly"/> 保護。class 級 <c>[Authorize]</c>；薄 controller——業務一律經
/// <see cref="ISender"/>。<strong>userId 一律取自 access token（<c>sub</c>），絕不採信請求主體</strong>（防越權，同 2FA/passkey）。
/// </summary>
[ApiController]
[ApiVersion("1.0")]
[Authorize]
[Route("api/v{version:apiVersion}/users")]
[Produces("application/json")]
public sealed class UsersController(ISender sender) : ApiControllerBase
{
    /// <summary>取得目前登入使用者的個人資料（PII 解密後回傳）。</summary>
    [HttpGet("me")]
    [ProducesResponseType<MyProfileResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetMyProfile(CancellationToken cancellationToken)
    {
        var result = await sender.Send(new GetMyProfileQuery(GetUserId()), cancellationToken);
        return result.Match<IActionResult>(profile => Ok(profile), errors => Problem(errors));
    }

    /// <summary>
    /// 更新目前登入使用者的個人資料（PII 加密後落地）。<strong>完整取代語意</strong>：未提供的欄位即清空。
    /// 成功回 204（用戶端已知送出的內容；canonical 狀態可再以 GET 取得）。
    /// </summary>
    [HttpPut("me")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    // 樂觀並發衝突（同一使用者列被並發改動）由 UserProfileService 回 user.profile_conflict → 409。
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> UpdateMyProfile(
        [FromBody] UpdateProfileCommand command, CancellationToken cancellationToken)
    {
        var result = await sender.Send(command with { UserId = GetUserId() }, cancellationToken);
        return result.Match<IActionResult>(_ => NoContent(), errors => Problem(errors));
    }

    /// <summary>
    /// 管理員列出使用者（keyset 分頁，依建立時間遞減；回非 PII 摘要）。limit 夾在 1..100，預設 20；可選 <c>fullName</c>
    /// 以姓名 blind index 精確過濾。需 <c>Admin</c> 角色（<see cref="AuthorizationPolicies.AdminOnly"/> 原則，
    /// 等同 <c>[Authorize(Roles = "Admin")]</c>）；非管理員回 403。
    /// </summary>
    [HttpGet]
    [Authorize(Policy = AuthorizationPolicies.AdminOnly)]
    [ProducesResponseType<KeysetPage<UserSummary>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> ListUsers(
        [FromQuery] string? cursor = null,
        [FromQuery] int limit = 20,
        [FromQuery] string? fullName = null,
        CancellationToken cancellationToken = default)
    {
        // 分頁筆數夾在合理範圍（friendly clamp，避免無界抓取；游標格式由 handler 解碼把關，無效回 400）。
        var query = new ListUsersQuery(cursor, Math.Clamp(limit, 1, 100), fullName);
        var result = await sender.Send(query, cancellationToken);
        return result.Match<IActionResult>(page => Ok(page), errors => Problem(errors));
    }
}
