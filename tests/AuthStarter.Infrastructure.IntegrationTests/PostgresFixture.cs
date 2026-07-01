using AuthStarter.Domain.Enums;
using AuthStarter.Infrastructure.Persistence;
using AuthStarter.Infrastructure.Persistence.Interceptors;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Respawn;
using Respawn.Graph;
using Testcontainers.PostgreSql;

namespace AuthStarter.Infrastructure.IntegrationTests;

/// <summary>
/// 啟動<strong>整輪測試共用的一個</strong> <c>postgres:17</c> 容器（Testcontainers）並套用 migrations，讓
/// Infrastructure 的持久化邏輯能對真正的 PostgreSQL（含 citext、原生 enum、bytea 等）執行整合測試。
/// <para>
/// 以 xUnit v3 的 <c>[assembly: AssemblyFixture]</c> 註冊，故整個測試組件只啟一次容器、migrate 一次；測試間的
/// 隔離改由 <see cref="Respawner"/> 在每個測試前 <see cref="ResetAsync"/> 清空所有資料表（保留 schema 與
/// migration 歷史）。這要求測試<strong>序列執行</strong>（見 <c>AssemblyInfo.cs</c> 的 <c>DisableTestParallelization</c>），
/// 否則並發測試會互相清掉對方的資料。
/// </para>
/// </summary>
public sealed class PostgresFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _container =
        new PostgreSqlBuilder("postgres:17").Build();

    // 基底 IdentityDbContext.OnModelCreating 從 ApplicationServiceProvider 上的 IdentityOptions 讀 schema 版本
    // （v3 才含 passkey 表）。提供與正式環境／migration 一致的 Version3，否則 context 模型會是 v1、與 v3 的
    // migration snapshot 不符，MigrateAsync 會以 PendingModelChangesWarning 失敗。
    private static readonly IServiceProvider IdentitySchemaServices = new ServiceCollection()
        .Configure<IdentityOptions>(options => options.Stores.SchemaVersion = IdentitySchemaVersions.Version3)
        .BuildServiceProvider();

    private NpgsqlDataSource? _dataSource;
    private Respawner? _respawner;

    public async ValueTask InitializeAsync()
    {
        await _container.StartAsync(TestContext.Current.CancellationToken);
        _dataSource = AppDataSource.Build(_container.GetConnectionString());

        await using var context = CreateContext(TimeProvider.System);
        await context.Database.MigrateAsync(TestContext.Current.CancellationToken);

        // migrate 完才建立 Respawner——以此刻的 schema 為基準，計算各表的 FK 相依順序（保留 migration 歷史表）。
        _respawner = await BuildRespawnerAsync(TestContext.Current.CancellationToken);
    }

    /// <summary>容器資料庫的池化 data source；供需要自行組裝 DI（例如 Identity stack）的測試直接取用。</summary>
    public NpgsqlDataSource DataSource => _dataSource!;

    /// <summary>建立一個指向容器資料庫的 <see cref="AppDbContext"/>，並掛上以指定時鐘記時間戳的稽核 interceptor。</summary>
    public AppDbContext CreateContext(TimeProvider clock) =>
        new(new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(_dataSource!, npgsql => npgsql
                .MigrationsAssembly(typeof(AppDbContext).Assembly.FullName)
                .MapEnum<NoteCategory>(AppDataSource.NoteCategoryPgType))
            .UseApplicationServiceProvider(IdentitySchemaServices) // 讓 schema 版本＝Version3（含 passkey 表）
            .AddInterceptors(new AuditSaveChangesInterceptor(clock))
            .Options);

    /// <summary>
    /// 清空容器資料庫中所有資料表的資料（保留 schema、原生 enum 型別與 <c>__EFMigrationsHistory</c>），
    /// 讓每個測試都從乾淨狀態開始。每個測試類別在 <c>InitializeAsync</c>（xUnit 每個測試方法各建一個類別實例）呼叫。
    /// </summary>
    public async ValueTask ResetAsync(CancellationToken cancellationToken = default)
    {
        // Respawn 的字串多載預設走 SqlConnection（SQL Server）；PostgreSQL 必須傳入開啟的 NpgsqlConnection。
        await using var connection = _dataSource!.CreateConnection();
        await connection.OpenAsync(cancellationToken);
        await _respawner!.ResetAsync(connection);
    }

    private async Task<Respawner> BuildRespawnerAsync(CancellationToken cancellationToken)
    {
        await using var connection = _dataSource!.CreateConnection();
        await connection.OpenAsync(cancellationToken);
        return await Respawner.CreateAsync(connection, new RespawnerOptions
        {
            DbAdapter = DbAdapter.Postgres,
            SchemasToInclude = ["public"],
            TablesToIgnore = [new Table("__EFMigrationsHistory")], // 保留 migration 歷史，避免被誤判為待套用
        });
    }

    public async ValueTask DisposeAsync()
    {
        if (_dataSource is not null)
        {
            await _dataSource.DisposeAsync();
        }

        await _container.DisposeAsync();
    }
}

/// <summary>可手動撥動的測試時鐘，用來精準觸發「過期」之類與時間相關的行為。</summary>
internal sealed class TestClock(DateTimeOffset start) : TimeProvider
{
    public DateTimeOffset UtcNow { get; set; } = start;

    public override DateTimeOffset GetUtcNow() => UtcNow;
}
