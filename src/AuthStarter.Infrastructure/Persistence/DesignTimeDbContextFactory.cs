using AuthStarter.Domain.Enums;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.Extensions.DependencyInjection;

namespace AuthStarter.Infrastructure.Persistence;

/// <summary>
/// 僅供 EF Core CLI（<c>dotnet ef migrations</c>）使用。建立一個 <see cref="AppDbContext"/>，並採用與執行階段
/// 相同的 Npgsql data-source 設定（動態 JSON + 原生列舉對應），使設計階段的模型與正式環境一致。
/// 在產生 migration 的過程中不會開啟任何資料庫連線。
/// </summary>
/// <remarks>
/// 基底 <c>IdentityDbContext.OnModelCreating</c> 從 <em>ApplicationServiceProvider 上的
/// <c>IOptions&lt;IdentityOptions&gt;</c></em> 讀取 schema 版本（v3 才含 passkey 表）。design-time 沒有完整 DI，
/// 故此處建一個僅含 <c>IdentityOptions（SchemaVersion = Version3）</c> 的最小 service provider，並以
/// <c>UseApplicationServiceProvider</c> 掛上，讓 migration 與 runtime 的 schema 一致（含 passkey 表）。
/// </remarks>
public sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<AppDbContext>
{
    public AppDbContext CreateDbContext(string[] args)
    {
        var connectionString =
            Environment.GetEnvironmentVariable("ConnectionStrings__Postgres")
            ?? "Host=localhost;Port=5432;Database=authstarter;Username=authstarter;Password=design-time-only";

        var dataSource = AppDataSource.Build(connectionString);

        // 最小 service provider：只為了讓基底 context 在 OnModelCreating 讀得到 SchemaVersion = Version3。
        var applicationServices = new ServiceCollection()
            .Configure<IdentityOptions>(options => options.Stores.SchemaVersion = IdentitySchemaVersions.Version3)
            .BuildServiceProvider();

        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(dataSource, npgsql => npgsql
                .MigrationsAssembly(typeof(AppDbContext).Assembly.FullName)
                .MapEnum<NoteCategory>(AppDataSource.NoteCategoryPgType))
            .UseApplicationServiceProvider(applicationServices)
            .Options;

        return new AppDbContext(options);
    }
}
