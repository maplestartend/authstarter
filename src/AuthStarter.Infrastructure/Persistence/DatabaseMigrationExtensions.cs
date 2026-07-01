using AuthStarter.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AuthStarter.Infrastructure;

/// <summary>
/// 開發環境便利功能：於啟動時套用尚未執行的 EF Core migrations。正式環境絕不自動遷移——
/// 多個 replica 同時啟動會競爭而導致 schema 僅套用一半——因此在正式環境改為以受控管的 migration bundle
/// 作為獨立的部署步驟執行（請參閱 Makefile 的 <c>bundle</c> target）。
/// </summary>
public static class DatabaseMigrationExtensions
{
    public static async Task MigrateDatabaseAsync(
        this IServiceProvider services, CancellationToken cancellationToken = default)
    {
        await using var scope = services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await context.Database.MigrateAsync(cancellationToken);
    }
}
