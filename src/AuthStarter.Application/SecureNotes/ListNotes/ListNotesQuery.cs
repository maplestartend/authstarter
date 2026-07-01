using AuthStarter.Application.Common.Messaging;
using AuthStarter.Application.Common.Pagination;
using AuthStarter.Application.SecureNotes.Common;
using ErrorOr;

namespace AuthStarter.Application.SecureNotes.ListNotes;

/// <summary>
/// 列出目前使用者的筆記（keyset 分頁，依建立時間遞減）。集合天生以擁有者為範圍——<see cref="UserId"/> 由 controller
/// 從 access token 帶入並於查詢中過濾，故<em>不</em>需 resource-based 授權。回傳摘要（不含內文）。
/// </summary>
/// <param name="UserId">擁有者使用者 id（取自權杖）。</param>
/// <param name="Cursor">上一頁回傳的不透明游標；<c>null</c>／空字串代表第一頁。</param>
/// <param name="Limit">本頁筆數上限（由 validator 限制範圍）。</param>
public sealed record ListNotesQuery(Guid UserId, string? Cursor, int Limit)
    : IRequest<ErrorOr<KeysetPage<NoteSummary>>>;
