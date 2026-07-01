using AuthStarter.Infrastructure.Identity;
using AuthStarter.Infrastructure.Persistence.ValueGeneration;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AuthStarter.Infrastructure.Persistence.Configurations;

/// <summary>讓 Identity 角色資料表使用與 schema 其他部分相同的 UUIDv7 用戶端產生主鍵。</summary>
internal sealed class AppRoleConfiguration : IEntityTypeConfiguration<AppRole>
{
    public void Configure(EntityTypeBuilder<AppRole> builder) =>
        builder.Property(role => role.Id).HasValueGenerator<UuidV7ValueGenerator>();
}
