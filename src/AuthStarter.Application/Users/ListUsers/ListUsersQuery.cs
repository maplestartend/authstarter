using AuthStarter.Application.Common.Messaging;
using AuthStarter.Application.Common.Pagination;
using AuthStarter.Application.Users.Common;
using ErrorOr;

namespace AuthStarter.Application.Users.ListUsers;

/// <summary>
/// 管理員列出使用者（keyset 分頁，依建立時間遞減），回非 PII 摘要。此查詢由 <c>AdminOnly</c> 原則保護的端點派發
/// （見 <c>UsersController</c>），故 query 本身不帶 userId。可選的 <see cref="FullName"/> 以姓名 blind index 精確過濾
/// （在 handler 計算 HMAC，不需也不會解密任何人的姓名）。
/// </summary>
/// <param name="Cursor">上一頁回傳的不透明游標；<c>null</c>／空字串代表第一頁。</param>
/// <param name="Limit">本頁筆數上限（由 controller 夾在合理範圍）。</param>
/// <param name="FullName">可選的精確姓名過濾（經 blind index 比對）；<c>null</c>／空白表示不過濾。</param>
public sealed record ListUsersQuery(string? Cursor, int Limit, string? FullName)
    : IRequest<ErrorOr<KeysetPage<UserSummary>>>;
