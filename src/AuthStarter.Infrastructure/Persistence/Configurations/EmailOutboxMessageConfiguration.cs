using AuthStarter.Infrastructure.Email;
using AuthStarter.Infrastructure.Persistence.Converters;
using AuthStarter.Infrastructure.Persistence.ValueGeneration;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AuthStarter.Infrastructure.Persistence.Configurations;

internal sealed class EmailOutboxMessageConfiguration : IEntityTypeConfiguration<EmailOutboxMessage>
{
    public void Configure(EntityTypeBuilder<EmailOutboxMessage> builder)
    {
        builder.ToTable("email_outbox");

        builder.HasKey(message => message.Id);
        builder.Property(message => message.Id).HasValueGenerator<UuidV7ValueGenerator>();

        builder.Property(message => message.ToEmail).HasMaxLength(256).IsRequired();
        builder.Property(message => message.Subject).HasMaxLength(200).IsRequired();
        builder.Property(message => message.Purpose).HasMaxLength(32).IsRequired();
        builder.Property(message => message.LastError).HasMaxLength(1000);

        // 內文為 AES-GCM 密文（含確認／重設連結的 token，絕不明文落盤）。
        builder.Property(message => message.HtmlBody)
            .HasConversion(new EncryptedFieldConverter(), new EncryptedFieldComparer())
            .HasColumnType("bytea")
            .IsRequired();
        builder.Property(message => message.TextBody)
            .HasConversion(new EncryptedFieldConverter(), new EncryptedFieldComparer())
            .HasColumnType("bytea")
            .IsRequired();

        // 取件查詢（SentAt IS NULL AND NextAttemptAt <= now）的部分索引：熱集只有未送出的列。
        builder.HasIndex(message => message.NextAttemptAt)
            .HasFilter("\"SentAt\" IS NULL");
    }
}
