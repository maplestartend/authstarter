using System.Reflection;
using AuthStarter.Application.Common.Interfaces;
using AuthStarter.Domain.Entities;
using AuthStarter.Domain.Enums;
using AuthStarter.Infrastructure.Identity;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace AuthStarter.Infrastructure.Persistence;

/// <summary>
/// EF Core 的 DbContext。繼承自 <see cref="IdentityDbContext{TUser,TRole,TKey}"/>，讓 Identity 掌管
/// 帳戶相關資料表，並加入領域聚合（<see cref="RefreshToken"/>、<see cref="SecureNote"/>）。
/// 實作 <see cref="IAppDbContext"/>，使 Application 層只相依於此 port，而非此具體型別；另實作
/// <see cref="IDataProtectionKeyContext"/>，供選配的 Data Protection key ring 持久化
/// （<c>DataProtection:PersistKeysToDatabase</c> 旗標，見 <c>IdentityServiceCollectionExtensions</c>）。
/// </summary>
/// <remarks>
/// Identity schema 版本（v3 才含 passkey 表 <c>AspNetUserPasskeys</c>）由基底 <c>OnModelCreating</c> 讀
/// <em>ApplicationServiceProvider 上的 <c>IdentityOptions.Stores.SchemaVersion</c></em> 決定：runtime 由
/// <c>AddIdentityCore</c> 設定的 Version3 生效；design-time（migration）則由 <see cref="DesignTimeDbContextFactory"/>
/// 透過 <c>UseApplicationServiceProvider</c> 提供同樣的 Version3，使 migration 正確含 passkey 表。
/// </remarks>
public sealed class AppDbContext(DbContextOptions<AppDbContext> options)
    : IdentityDbContext<AppUser, AppRole, Guid>(options), IAppDbContext, IDataProtectionKeyContext
{
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();

    public DbSet<SecureNote> SecureNotes => Set<SecureNote>();

    /// <summary>Data Protection key ring 的持久化儲存表（僅在 PersistKeysToDatabase=true 時實際被讀寫）。</summary>
    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

    /// <summary>持久化寄信 outbox（Infrastructure 內部實作細節，內文為 AES-GCM 密文）。</summary>
    internal DbSet<Email.EmailOutboxMessage> EmailOutbox => Set<Email.EmailOutboxMessage>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        // 下方實體設定所使用的 PostgreSQL extension 與原生 enum 型別。
        builder.HasPostgresExtension("citext");
        builder.HasPostgresEnum<NoteCategory>(name: AppDataSource.NoteCategoryPgType);

        builder.ApplyConfigurationsFromAssembly(Assembly.GetExecutingAssembly());
    }
}
