using AuthStarter.Domain.Enums;
using AuthStarter.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Respawn;
using Respawn.Graph;
using Testcontainers.PostgreSql;

namespace AuthStarter.Api.IntegrationTests;

/// <summary>
/// <strong>整輪 Api 整合測試共用的單一</strong> <c>postgres:17</c> 容器（以 xUnit v3 的 <c>[assembly: AssemblyFixture]</c>
/// 註冊）。整個測試組件只啟一次容器、migrate 一次，並建立一個 <see cref="Respawner"/>；各
/// <see cref="Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory{TEntryPoint}"/> 注入本 fixture、共用同一條連線字串
/// （不再各自開容器），測試之間以 <see cref="ResetAsync"/> 清空所有資料表達成隔離。
/// <para>
/// 共用容器 + 每測試前 Respawn 重置要求測試<strong>序列執行</strong>（見 <c>AssemblyInfo.cs</c> 的
/// <c>DisableTestParallelization</c>，本組件本來就因 Serilog 行程級 bootstrap logger 而停用平行化）。
/// </para>
/// </summary>
public sealed class PostgresContainerFixture : IAsyncLifetime
{
    // 必須與 Infrastructure 的 AppDataSource.NoteCategoryPgType 一致（該型別 internal、不可跨組件參考）。
    private const string NoteCategoryPgType = "note_category";

    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:17").Build();

    // 基底 IdentityDbContext.OnModelCreating 從 ApplicationServiceProvider 上的 IdentityOptions 讀 schema 版本
    // （v3 才含 passkey 表）。提供與正式環境／migration 一致的 Version3，否則 context 模型會是 v1、與 v3 的
    // migration snapshot 不符，MigrateAsync 會以 PendingModelChangesWarning 失敗。
    private static readonly IServiceProvider IdentitySchemaServices = new ServiceCollection()
        .Configure<IdentityOptions>(options => options.Stores.SchemaVersion = IdentitySchemaVersions.Version3)
        .BuildServiceProvider();

    private NpgsqlDataSource? _dataSource;
    private Respawner? _respawner;

    /// <summary>容器資料庫的連線字串；各 WebApplicationFactory 以此覆寫 <c>ConnectionStrings:Postgres</c>。</summary>
    public string ConnectionString => _container.GetConnectionString();

    public async ValueTask InitializeAsync()
    {
        await _container.StartAsync(TestContext.Current.CancellationToken);

        // 與 Infrastructure 的 AppDataSource.Build 等效（該型別 internal、此處內聯）：池化 + 動態 JSON + 原生 enum 映射。
        var dataSourceBuilder = new NpgsqlDataSourceBuilder(_container.GetConnectionString());
        dataSourceBuilder.EnableDynamicJson();
        dataSourceBuilder.MapEnum<NoteCategory>(NoteCategoryPgType);
        _dataSource = dataSourceBuilder.Build();

        // 啟動時先 migrate 一次（app 的 dev migrate-on-startup 隨後將看到無待套用、成為 no-op）。
        await using (var context = CreateMigrationContext())
        {
            await context.Database.MigrateAsync(TestContext.Current.CancellationToken);
        }

        // migrate 完才建立 Respawner——以此刻的 schema 計算各表 FK 相依順序（保留 migration 歷史表）。
        _respawner = await BuildRespawnerAsync(TestContext.Current.CancellationToken);
    }

    /// <summary>
    /// 清空容器資料庫中所有資料表的資料（保留 schema、原生 enum 型別與 <c>__EFMigrationsHistory</c>），讓每個測試
    /// 都從乾淨狀態開始。每個測試類別在 <c>InitializeAsync</c>（xUnit 每個測試方法各建一個類別實例）呼叫。
    /// </summary>
    public async ValueTask ResetAsync(CancellationToken cancellationToken = default)
    {
        // Respawn 的字串多載預設走 SqlConnection（SQL Server）；PostgreSQL 必須傳入開啟的 NpgsqlConnection。
        await using var connection = _dataSource!.CreateConnection();
        await connection.OpenAsync(cancellationToken);
        await _respawner!.ResetAsync(connection);
    }

    private AppDbContext CreateMigrationContext() =>
        new(new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(_dataSource!, npgsql => npgsql
                .MigrationsAssembly(typeof(AppDbContext).Assembly.FullName)
                .MapEnum<NoteCategory>(NoteCategoryPgType))
            .UseApplicationServiceProvider(IdentitySchemaServices) // 讓 schema 版本＝Version3（含 passkey 表）
            .Options);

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
