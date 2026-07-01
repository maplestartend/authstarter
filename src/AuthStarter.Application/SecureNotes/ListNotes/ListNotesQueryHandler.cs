using AuthStarter.Application.Common.Interfaces;
using AuthStarter.Application.Common.Messaging;
using AuthStarter.Application.Common.Pagination;
using AuthStarter.Application.SecureNotes.Common;
using ErrorOr;
using Microsoft.EntityFrameworkCore;

namespace AuthStarter.Application.SecureNotes.ListNotes;

/// <summary>
/// 以 keyset（seek）分頁列出擁有者的筆記：排序鍵為 <c>(CreatedAt, Id)</c> 遞減（Id 為同時間的決勝鍵，保證全序與穩定分頁）。
/// 多取一筆（limit+1）以判斷是否還有下一頁，並據此產生下一頁游標。游標格式不正確回 <see cref="ErrorType.Validation"/>。
/// 回傳<em>摘要</em>（不含內文），避免對整頁逐筆解密。
/// </summary>
internal sealed class ListNotesQueryHandler(IAppDbContext dbContext)
    : IRequestHandler<ListNotesQuery, ErrorOr<KeysetPage<NoteSummary>>>
{
    private static readonly Error InvalidCursor =
        Error.Validation("note.invalid_cursor", "The pagination cursor is invalid.");

    public async Task<ErrorOr<KeysetPage<NoteSummary>>> Handle(
        ListNotesQuery request, CancellationToken cancellationToken)
    {
        var query = dbContext.SecureNotes
            .AsNoTracking()
            .Where(note => note.OwnerId == request.UserId);

        if (!string.IsNullOrEmpty(request.Cursor))
        {
            if (!KeysetCursor.TryDecode(request.Cursor, out var cursor))
            {
                return InvalidCursor;
            }

            // seek 條件：嚴格小於游標的複合鍵（與 ORDER BY 遞減一致）。
            query = query.Where(note =>
                note.CreatedAt < cursor.CreatedAt
                || (note.CreatedAt == cursor.CreatedAt && note.Id < cursor.Id));
        }

        var rows = await query
            .OrderByDescending(note => note.CreatedAt)
            .ThenByDescending(note => note.Id)
            .Take(request.Limit + 1) // 多取一筆以判斷是否還有下一頁
            .ToListAsync(cancellationToken);

        var hasMore = rows.Count > request.Limit;
        var items = rows
            .Take(request.Limit)
            .Select(note => new NoteSummary(note.Id, note.Title, note.Category, note.Tags, note.CreatedAt))
            .ToList();

        var nextCursor = hasMore && items.Count > 0
            ? new KeysetCursor(items[^1].CreatedAt, items[^1].Id).Encode()
            : null;

        return new KeysetPage<NoteSummary>(items, nextCursor);
    }
}
