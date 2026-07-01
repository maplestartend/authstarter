namespace AuthStarter.Application.Users.Common;

/// <summary>
/// PII 欄位加密所用的邏輯欄位名稱；同時是 AES-GCM 的 AAD（綁定密文到此欄位，防跨欄位重放）。加解密必須使用相同名稱。
/// 與 SecureNotes 的 <c>SecureNoteFields</c> 同手法。
/// </summary>
internal static class UserProfileFields
{
    public const string FullName = "user.full_name";

    public const string DateOfBirth = "user.date_of_birth";
}

/// <summary>
/// 目前登入使用者的個人資料（PII 已解密）。供 <c>GET /api/v1/users/me</c> 回傳。Email、角色與時間戳為帳號層級
/// 非加密資料；<see cref="FullName"/>／<see cref="DateOfBirth"/> 由加密欄位解密而來（未設定則為 <c>null</c>）。
/// </summary>
/// <param name="Email">登入信箱。</param>
/// <param name="FullName">全名（已解密；未設定為 null）。</param>
/// <param name="DateOfBirth">出生日期（已解密；未設定為 null）。</param>
/// <param name="Roles">使用者角色（可為空）。</param>
/// <param name="EmailConfirmed">信箱是否已確認。</param>
/// <param name="TwoFactorEnabled">是否已啟用兩步驟驗證。</param>
/// <param name="CreatedAt">帳號建立時間（UTC）。</param>
/// <param name="UpdatedAt">最後更新時間（UTC）。</param>
public sealed record MyProfileResponse(
    string Email,
    string? FullName,
    DateOnly? DateOfBirth,
    IReadOnlyList<string> Roles,
    bool EmailConfirmed,
    bool TwoFactorEnabled,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

/// <summary>
/// 管理員使用者清單的單筆摘要。<strong>刻意不含加密 PII</strong>（FullName／DateOfBirth）——清單只回帳號管理層級的
/// 非機密欄位，避免在列表中對整頁逐筆解密、也縮小敏感資料的暴露面。
/// </summary>
/// <param name="Id">使用者 id。</param>
/// <param name="Email">登入信箱。</param>
/// <param name="EmailConfirmed">信箱是否已確認。</param>
/// <param name="TwoFactorEnabled">是否已啟用兩步驟驗證。</param>
/// <param name="Roles">使用者角色（可為空）。</param>
/// <param name="CreatedAt">帳號建立時間（UTC）。</param>
public sealed record UserSummary(
    Guid Id,
    string Email,
    bool EmailConfirmed,
    bool TwoFactorEnabled,
    IReadOnlyList<string> Roles,
    DateTimeOffset CreatedAt);
