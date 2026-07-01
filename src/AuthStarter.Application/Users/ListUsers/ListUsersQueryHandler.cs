using AuthStarter.Application.Common.Interfaces;
using AuthStarter.Application.Common.Messaging;
using AuthStarter.Application.Common.Pagination;
using AuthStarter.Application.Users.Common;
using ErrorOr;

namespace AuthStarter.Application.Users.ListUsers;

/// <summary>
/// 管理員的使用者清單：在本層解碼 keyset 游標（壞游標回 <see cref="ErrorType.Validation"/>→400），並對可選的姓名過濾
/// 計算 blind index（<see cref="IBlindIndex"/>，與儲存時相同的 HMAC），再交由 <see cref="IUserProfileService"/> 執行
/// keyset seek 查詢。重用 M9a 的 <see cref="KeysetCursor"/>／<see cref="KeysetPage{T}"/>；只回非 PII 摘要（不解密任何 PII）。
/// </summary>
internal sealed class ListUsersQueryHandler(
    IUserProfileService profiles,
    IBlindIndex blindIndex) : IRequestHandler<ListUsersQuery, ErrorOr<KeysetPage<UserSummary>>>
{
    private static readonly Error InvalidCursor =
        Error.Validation("user.invalid_cursor", "The pagination cursor is invalid.");

    public async Task<ErrorOr<KeysetPage<UserSummary>>> Handle(
        ListUsersQuery request, CancellationToken cancellationToken)
    {
        KeysetCursor? cursor = null;
        if (!string.IsNullOrEmpty(request.Cursor))
        {
            if (!KeysetCursor.TryDecode(request.Cursor, out var decoded))
            {
                return InvalidCursor;
            }

            cursor = decoded;
        }

        // 姓名精確過濾：計算 blind index（不解密、不洩漏任何人的姓名明文）。空白＝不過濾。
        var nameBlindIndex = string.IsNullOrWhiteSpace(request.FullName)
            ? null
            : blindIndex.Compute(request.FullName);

        return await profiles.ListUsersAsync(cursor, request.Limit, nameBlindIndex, cancellationToken);
    }
}
