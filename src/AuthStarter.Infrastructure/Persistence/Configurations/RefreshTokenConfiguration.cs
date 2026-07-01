using AuthStarter.Domain.Entities;
using AuthStarter.Infrastructure.Identity;
using AuthStarter.Infrastructure.Persistence.ValueGeneration;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AuthStarter.Infrastructure.Persistence.Configurations;

internal sealed class RefreshTokenConfiguration : IEntityTypeConfiguration<RefreshToken>
{
    public void Configure(EntityTypeBuilder<RefreshToken> builder)
    {
        builder.ToTable("refresh_tokens");

        builder.HasKey(token => token.Id);
        builder.Property(token => token.Id).HasValueGenerator<UuidV7ValueGenerator>();

        // 僅儲存不透明 token 的 SHA-256 雜湊；原始值永遠不會寫入資料庫。
        builder.Property(token => token.TokenHash).HasColumnType("bytea").IsRequired();
        builder.Property(token => token.ReplacedByTokenHash).HasColumnType("bytea");

        builder.Property(token => token.Family).IsRequired();
        builder.Property(token => token.ExpiresAt).IsRequired();

        // 提交的 token 是依雜湊查找的——設為唯一，因此一個雜湊只對應到恰好一筆資料列。
        // 並發安全的輪替由 RefreshTokenService 以條件式 UPDATE（compare-and-swap）達成，不需額外的並行欄位。
        builder.HasIndex(token => token.TokenHash).IsUnique();
        // 重複使用偵測會撤銷整個 family；依使用者撤銷則會列出該使用者的所有 token。
        builder.HasIndex(token => token.Family);
        builder.HasIndex(token => token.UserId);

        builder.HasOne<AppUser>()
            .WithMany()
            .HasForeignKey(token => token.UserId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
