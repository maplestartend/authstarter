using AuthStarter.Infrastructure.Identity;
using AuthStarter.Infrastructure.Persistence.Converters;
using AuthStarter.Infrastructure.Persistence.ValueGeneration;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace AuthStarter.Infrastructure.Persistence.Configurations;

/// <summary>
/// 針對 PostgreSQL 調校 Identity 使用者資料表：使用由用戶端產生的 UUIDv7 主鍵（提升索引區域性），
/// email 欄位採 <c>citext</c> 型別讓比較與查詢不分大小寫，並在 NormalizedEmail 上建立<em>唯一</em>索引，
/// 由資料庫層原子性地保證「一信箱一帳號」。注意分工：<c>citext</c> 只負責不分大小寫，唯一性來自此唯一索引
/// （Identity 預設的 EmailIndex 是非唯一的，<c>RequireUniqueEmail</c> 也只是應用層的非原子檢查）。
/// M9b 另加靜態加密的 PII 欄位（<c>FullName</c>／<c>DateOfBirth</c> bytea 密文）與姓名 blind index。
/// </summary>
internal sealed class AppUserConfiguration : IEntityTypeConfiguration<AppUser>
{
    public void Configure(EntityTypeBuilder<AppUser> builder)
    {
        builder.Property(user => user.Id).HasValueGenerator<UuidV7ValueGenerator>();

        // citext = 不分大小寫的文字型別；由資料庫負責落實，不需要 LOWER() 函式索引。
        builder.Property(user => user.Email).HasColumnType("citext");
        builder.Property(user => user.NormalizedEmail).HasColumnType("citext");

        // 以唯一索引在 DB 層原子性地落實「一信箱一帳號」，攔下並發註冊造成的重複 email——
        // 應用層的 RequireUniqueEmail（先查再寫）本身有 check-then-act race。沿用 Identity 同名的
        // "EmailIndex"，等同把預設的非唯一索引升級為唯一（citext 欄位上的唯一索引自動不分大小寫）。
        builder.HasIndex(user => user.NormalizedEmail).IsUnique().HasDatabaseName("EmailIndex");

        // ── M9b：靜態加密的 PII 欄位 ─────────────────────────────────────────────
        // FullName / DateOfBirth 經 ValueConverter 將 EncryptedField <-> bytea 互轉（搭配以內容為基礎的比較器）。
        // 這些位元組已是 AES-GCM 密文——converter 只搬移位元組，加密發生在 Application 用例層（IFieldEncryptor）。
        // 屬性為可空（EncryptedField?），EF 對 null 不套用 converter，故欄位本身可空（NULL = 未設定）。
        // 轉型成非泛型 ValueConverter/ValueComparer 以選用非泛型多載：屬性為可空（EncryptedField?）而 converter
        // 宣告為非可空（EncryptedField），泛型多載會因可空標註不符而報錯；EncryptedField? 與 EncryptedField 的 CLR 型別
        // 相同（可空僅是標註），EF 對 null 自行處理、不呼叫 converter，故非泛型多載在執行期完全正確（與 SecureNote.Content 同 converter）。
        builder.Property(user => user.FullName)
            .HasConversion((ValueConverter)new EncryptedFieldConverter(), new EncryptedFieldComparer())
            .HasColumnType("bytea");

        builder.Property(user => user.DateOfBirth)
            .HasConversion((ValueConverter)new EncryptedFieldConverter(), new EncryptedFieldComparer())
            .HasColumnType("bytea");

        // 姓名 blind index（HMAC-SHA256）。bytea、可空（未設姓名即 NULL）。建普通索引以加速管理員依姓名的精確相等查詢
        // （非唯一：不同使用者可能同名）。明文不落地，僅其帶金鑰 HMAC。
        builder.Property(user => user.FullNameBlindIndex).HasColumnType("bytea");
        builder.HasIndex(user => user.FullNameBlindIndex);

        // 支撐 ListUsers（管理員）的 keyset（seek）分頁：以 (CreatedAt, Id) 遞減排序加 seek 條件。複合索引讓查詢走
        // index-ordered seek、免去對整張使用者表排序，維持 keyset「深頁不隨頁數變慢」的優勢（與 SecureNotes 同手法）。
        builder.HasIndex(user => new { user.CreatedAt, user.Id })
            .IsDescending(true, true);
    }
}
