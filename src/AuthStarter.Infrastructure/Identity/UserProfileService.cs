using AuthStarter.Application.Common.Interfaces;
using AuthStarter.Application.Common.Pagination;
using AuthStarter.Application.Users.Common;
using AuthStarter.Infrastructure.Persistence;
using ErrorOr;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace AuthStarter.Infrastructure.Identity;

/// <summary>
/// <see cref="IUserProfileService"/> 的實作：把 <c>UserManager&lt;AppUser&gt;</c> 與 <see cref="AppDbContext"/> 包進
/// Application 的 port（因 <c>AppUser</c> 屬 Infrastructure，Application 不能直接參考）。負責讀取／更新個人資料與
/// 管理員的 keyset 使用者清單。註冊為 Scoped（相依 scoped 的 UserManager／DbContext）。
/// <para>
/// 本服務<strong>只搬移密文</strong>：PII（<c>FullName</c>／<c>DateOfBirth</c>）以不透明的 <c>EncryptedField</c> 進出，
/// 加解密一律由 Application 用例層負責；此處絕不接觸明文。
/// </para>
/// </summary>
internal sealed class UserProfileService(
    UserManager<AppUser> userManager,
    AppDbContext dbContext) : IUserProfileService
{
    private static readonly Error NotFound = Error.NotFound("user.not_found", "User profile not found.");

    // 並發衝突（樂觀並發 ConcurrencyStamp 不符）→ Conflict（409），讓用戶端重試。與 M6 refresh 輪替衝突的處理一致。
    private static readonly Error UpdateConflict =
        Error.Conflict("user.profile_conflict", "The profile was updated concurrently. Please retry.");

    private static readonly Error UpdateFailed =
        Error.Failure("user.update_failed", "Failed to update the user profile.");

    public async Task<UserProfileData?> GetProfileAsync(Guid userId, CancellationToken cancellationToken)
    {
        var user = await userManager.FindByIdAsync(userId.ToString());
        if (user is null)
        {
            return null;
        }

        var roles = await userManager.GetRolesAsync(user);
        return new UserProfileData(
            user.Email!,
            user.FullName,
            user.DateOfBirth,
            [.. roles],
            user.EmailConfirmed,
            user.TwoFactorEnabled,
            user.CreatedAt,
            user.UpdatedAt);
    }

    public async Task<ErrorOr<Success>> UpdateProfileAsync(
        Guid userId, UserProfileUpdate update, CancellationToken cancellationToken)
    {
        var user = await userManager.FindByIdAsync(userId.ToString());
        if (user is null)
        {
            return NotFound;
        }

        // 完整取代：null 欄位即清空。FullName 與其 blind index 一起設定/清空，確保查詢索引與密文不會不同步。
        user.FullName = update.FullName;
        user.FullNameBlindIndex = update.FullNameBlindIndex;
        user.DateOfBirth = update.DateOfBirth;

        // 經 UserManager 更新（會更新 ConcurrencyStamp；SaveChanges 觸發稽核 interceptor 蓋 UpdatedAt）。
        var result = await userManager.UpdateAsync(user);
        if (result.Succeeded)
        {
            return Result.Success;
        }

        // 樂觀並發衝突：同一使用者列在 FindById 與 UpdateAsync 之間被其他寫入（如登入重置失敗計數、另一次更新）改動，
        // ConcurrencyStamp 不符 → UserStore 回傳 ConcurrencyFailure（不拋例外）。映射為 Conflict（409）供重試，
        // 而非落到通用 Failure（500）。其餘非預期失敗才回 UpdateFailed。
        return result.Errors.Any(error => error.Code == "ConcurrencyFailure") ? UpdateConflict : UpdateFailed;
    }

    public async Task<KeysetPage<UserSummary>> ListUsersAsync(
        KeysetCursor? cursor, int limit, byte[]? fullNameBlindIndex, CancellationToken cancellationToken)
    {
        var query = dbContext.Users.AsNoTracking();

        if (fullNameBlindIndex is not null)
        {
            // 以姓名 blind index 精確相等過濾（bytea =）。明文從不參與查詢，只比對其帶金鑰 HMAC。
            query = query.Where(user => user.FullNameBlindIndex == fullNameBlindIndex);
        }

        if (cursor is not null)
        {
            // seek 條件：嚴格小於游標的複合鍵（與 ORDER BY 遞減一致）。
            query = query.Where(user =>
                user.CreatedAt < cursor.CreatedAt
                || (user.CreatedAt == cursor.CreatedAt && user.Id < cursor.Id));
        }

        // 只投影非 PII 欄位（不載入加密的 FullName／DateOfBirth／PasswordHash 等），多取一筆判斷是否還有下一頁。
        var rows = await query
            .OrderByDescending(user => user.CreatedAt)
            .ThenByDescending(user => user.Id)
            .Take(limit + 1)
            .Select(user => new UserRow(
                user.Id, user.Email!, user.EmailConfirmed, user.TwoFactorEnabled, user.CreatedAt))
            .ToListAsync(cancellationToken);

        var hasMore = rows.Count > limit;
        var pageRows = rows.Take(limit).ToList();

        // 一次查詢取回本頁所有使用者的角色（避免每筆一次查詢的 N+1）。
        var pageIds = pageRows.Select(row => row.Id).ToList();
        var rolePairs = await (
                from userRole in dbContext.UserRoles
                join role in dbContext.Roles on userRole.RoleId equals role.Id
                where pageIds.Contains(userRole.UserId)
                select new { userRole.UserId, role.Name })
            .ToListAsync(cancellationToken);
        var rolesByUser = rolePairs
            .GroupBy(pair => pair.UserId)
            .ToDictionary(group => group.Key, group => (IReadOnlyList<string>)[.. group.Select(pair => pair.Name!)]);

        var items = pageRows
            .Select(row => new UserSummary(
                row.Id,
                row.Email,
                row.EmailConfirmed,
                row.TwoFactorEnabled,
                rolesByUser.GetValueOrDefault(row.Id, []),
                row.CreatedAt))
            .ToList();

        var nextCursor = hasMore && items.Count > 0
            ? new KeysetCursor(items[^1].CreatedAt, items[^1].Id).Encode()
            : null;

        return new KeysetPage<UserSummary>(items, nextCursor);
    }

    // 投影用的內部列（避免在 Select 內具現化整個 AppUser，連帶讀出加密 PII）。
    private sealed record UserRow(
        Guid Id, string Email, bool EmailConfirmed, bool TwoFactorEnabled, DateTimeOffset CreatedAt);
}
