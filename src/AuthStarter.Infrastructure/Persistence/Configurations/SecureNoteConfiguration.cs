using AuthStarter.Domain.Entities;
using AuthStarter.Infrastructure.Identity;
using AuthStarter.Infrastructure.Persistence.Converters;
using AuthStarter.Infrastructure.Persistence.ValueGeneration;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AuthStarter.Infrastructure.Persistence.Configurations;

internal sealed class SecureNoteConfiguration : IEntityTypeConfiguration<SecureNote>
{
    public void Configure(EntityTypeBuilder<SecureNote> builder)
    {
        builder.ToTable("secure_notes");

        builder.HasKey(note => note.Id);
        builder.Property(note => note.Id).HasValueGenerator<UuidV7ValueGenerator>();

        builder.Property(note => note.Title).HasMaxLength(200).IsRequired();

        // 靜態加密的內文：透過 ValueConverter 將 EncryptedField <-> bytea 互轉（並搭配以內容為基礎的比較器）。
        builder.Property(note => note.Content)
            .HasConversion(new EncryptedFieldConverter(), new EncryptedFieldComparer())
            .HasColumnName("content")
            .HasColumnType("bytea")
            .IsRequired();

        // 原生 PostgreSQL 列舉：由模型上的 HasPostgresEnum 宣告型別、資料來源的 MapEnum 負責 CLR <-> PG 列舉對應，
        // EF 即會把此屬性原生映射為 note_category（欄位型別與寫入參數皆為列舉，而非 int）。不可加 HasColumnType——
        // 那會讓 EF 把屬性當 int、僅強制 DDL 欄位型別，導致寫入送出 integer 與 note_category 欄位衝突（42804）。
        builder.Property(note => note.Category)
            .IsRequired();

        // 標籤以 jsonb 儲存並建立 GIN 索引，使得包含查詢（tags @> '["x"]'）能透過索引加速。
        builder.Property(note => note.Tags).HasColumnType("jsonb");
        builder.HasIndex(note => note.Tags).HasMethod("gin");

        // 支撐 ListNotes 的 keyset（seek）分頁：以 OwnerId 過濾、(CreatedAt, Id) 遞減排序加 seek 條件。複合索引
        // (OwnerId, CreatedAt DESC, Id DESC) 讓查詢走 index-ordered seek、免去對整個 owner 列集排序，維持 keyset
        // 「深頁不隨頁數變慢」的核心優勢。其最左前綴 (OwnerId) 同時涵蓋以 OwnerId 過濾／FK cascade 的查詢，故不再另建單欄索引。
        builder.HasIndex(note => new { note.OwnerId, note.CreatedAt, note.Id })
            .IsDescending(false, true, true);

        builder.HasOne<AppUser>()
            .WithMany()
            .HasForeignKey(note => note.OwnerId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
