using AuthStarter.Domain.Common;
using AuthStarter.Domain.ValueObjects;
using Microsoft.AspNetCore.Identity;

namespace AuthStarter.Infrastructure.Identity;

/// <summary>
/// 應用程式使用者。ASP.NET Core Identity 純粹作為認證憑據的<em>儲存層</em>
/// （帳號、lockout、電子郵件確認、2FA、passkey 相關底層）使用；密碼雜湊（Argon2id）、
/// JWT 簽發以及 refresh token 輪替都在 crypto/token 服務中手動實作。
/// </summary>
/// <remarks>
/// M9b：加入<strong>靜態加密</strong>的個人資料（PII）欄位。<see cref="FullName"/> 與 <see cref="DateOfBirth"/>
/// 以 <see cref="EncryptedField"/>（AES-256-GCM 密文，bytea）儲存——加解密在 Application 用例層以 <c>IFieldEncryptor</c>
/// 進行，本實體只持有不透明密文，DB 永遠看不到明文。<see cref="FullNameBlindIndex"/> 是姓名正規化後的帶金鑰 HMAC
/// （blind index，金鑰獨立於欄位加密金鑰），讓「不透明、無法索引」的加密姓名仍可被管理員以精確相等查詢。
/// </remarks>
public sealed class AppUser : IdentityUser<Guid>, IAuditable
{
    /// <summary>使用者全名（PII）。以 AES-256-GCM 密文靜態儲存；<c>null</c> 表示未設定。加解密在 Application 層。</summary>
    public EncryptedField? FullName { get; set; }

    /// <summary>
    /// 姓名的 blind index：正規化全名的 HMAC-SHA256（金鑰獨立於欄位加密金鑰）。讓加密後不透明的
    /// <see cref="FullName"/> 仍可被精確相等查詢（管理員依姓名搜尋）。明文絕不落地，僅存其 HMAC。
    /// </summary>
    public byte[]? FullNameBlindIndex { get; set; }

    /// <summary>出生日期（PII）。以 AES-256-GCM 密文靜態儲存（內部編碼為 ISO 日期字串）；<c>null</c> 表示未設定。</summary>
    public EncryptedField? DateOfBirth { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}
