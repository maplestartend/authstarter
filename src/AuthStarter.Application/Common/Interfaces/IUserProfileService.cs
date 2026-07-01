using AuthStarter.Application.Common.Pagination;
using AuthStarter.Application.Users.Common;
using AuthStarter.Domain.ValueObjects;
using ErrorOr;

namespace AuthStarter.Application.Common.Interfaces;

/// <summary>
/// 對「使用者個人資料（PII）」儲存層的 port。實作（包 <c>UserManager&lt;AppUser&gt;</c> 與 <c>AppDbContext</c>）位於
/// Infrastructure——因為 <c>AppUser</c> 屬 Infrastructure（Identity），Application 不能直接參考它，故 <c>IAppDbContext</c>
/// 也<em>不</em>暴露使用者集合，改以此 port 隔離。
/// <para>
/// 關鍵分工：<strong>PII 的加解密一律發生在 Application 用例層</strong>（以 <c>IFieldEncryptor</c>／<c>IBlindIndex</c>），
/// 本 port 只搬移不透明的 <see cref="EncryptedField"/> 密文與 blind index（byte[]）並負責持久化／查詢——實作絕不接觸明文。
/// </para>
/// </summary>
public interface IUserProfileService
{
    /// <summary>
    /// 讀取指定使用者的個人資料（PII 欄位以加密形式回傳，由呼叫端解密）。找不到使用者回 <c>null</c>
    /// （例如權杖有效但帳號已被刪除）。
    /// </summary>
    Task<UserProfileData?> GetProfileAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>
    /// 以<strong>完整取代</strong>語意更新個人資料：<see cref="UserProfileUpdate"/> 中為 <c>null</c> 的欄位即清空該欄。
    /// 傳入的 PII 必須已由呼叫端加密（本實作只持久化密文）。找不到使用者回 <see cref="ErrorType.NotFound"/>。
    /// </summary>
    Task<ErrorOr<Success>> UpdateProfileAsync(Guid userId, UserProfileUpdate update, CancellationToken cancellationToken);

    /// <summary>
    /// 管理員用：以 keyset（seek）分頁列出使用者（依建立時間遞減），回<strong>非 PII</strong> 摘要。游標已由呼叫端
    /// 解碼把關（<c>null</c> 表第一頁）。<paramref name="fullNameBlindIndex"/> 非 <c>null</c> 時，以姓名 blind index
    /// 做精確相等過濾（呼叫端對搜尋字串計算同一把 HMAC）。
    /// </summary>
    Task<KeysetPage<UserSummary>> ListUsersAsync(
        KeysetCursor? cursor, int limit, byte[]? fullNameBlindIndex, CancellationToken cancellationToken);
}

/// <summary>
/// 自儲存層讀出的使用者個人資料：PII 欄位維持<em>加密</em>（由呼叫端解密），其餘為帳號層級非機密欄位。
/// </summary>
/// <param name="Email">登入信箱。</param>
/// <param name="FullName">加密的全名（未設定為 null）。</param>
/// <param name="DateOfBirth">加密的出生日期（未設定為 null）。</param>
/// <param name="Roles">使用者角色（可為空）。</param>
/// <param name="EmailConfirmed">信箱是否已確認。</param>
/// <param name="TwoFactorEnabled">是否已啟用兩步驟驗證。</param>
/// <param name="CreatedAt">帳號建立時間（UTC）。</param>
/// <param name="UpdatedAt">最後更新時間（UTC）。</param>
public sealed record UserProfileData(
    string Email,
    EncryptedField? FullName,
    EncryptedField? DateOfBirth,
    IReadOnlyList<string> Roles,
    bool EmailConfirmed,
    bool TwoFactorEnabled,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

/// <summary>
/// 更新個人資料的承載（完整取代）：已加密的 PII 與其 blind index。<c>null</c> 欄位代表清空。
/// </summary>
/// <param name="FullName">加密的全名（null＝清空）。</param>
/// <param name="FullNameBlindIndex">全名的 blind index HMAC（與 <see cref="FullName"/> 同步設定/清空，供精確查詢）。</param>
/// <param name="DateOfBirth">加密的出生日期（null＝清空）。</param>
public sealed record UserProfileUpdate(
    EncryptedField? FullName,
    byte[]? FullNameBlindIndex,
    EncryptedField? DateOfBirth);
