using AuthStarter.Application.Common.Interfaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace AuthStarter.Infrastructure.Tokens;

/// <summary>
/// 定期刪除已過期的 refresh token 列，避免資料表無限增長。以 <see cref="DbSet{TEntity}"/> 的
/// <c>ExecuteDeleteAsync</c> 做集合刪除（不載入實體）。只刪「已過期」者是安全的：過期後即使被重放也會
/// 因過期而被拒，無需為了重用偵測而保留。背景服務為 Singleton，故每輪自行開一個 scope 取得 scoped 的
/// <see cref="IAppDbContext"/>。
/// </summary>
internal sealed class ExpiredRefreshTokenCleanupService(
    IServiceScopeFactory scopeFactory,
    TimeProvider timeProvider,
    IOptions<RefreshTokenCleanupOptions> options,
    ILogger<ExpiredRefreshTokenCleanupService> logger) : BackgroundService
{
    private readonly RefreshTokenCleanupOptions _options = options.Value;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_options.Enabled)
        {
            logger.LogInformation("Expired refresh-token cleanup is disabled by configuration.");
            return;
        }

        // 防禦性檢查：非正值的間隔會讓 PeriodicTimer 的建構子擲例外（且發生在下方 try/catch 之外）。
        // 啟動時的 RefreshTokenCleanupOptionsValidator 已會擋下，此處再守一道，避免背景服務啟動即崩潰。
        if (_options.Interval <= TimeSpan.Zero)
        {
            logger.LogError(
                "Expired refresh-token cleanup interval must be positive; was {Interval}. Cleanup will not run.",
                _options.Interval);
            return;
        }

        using var timer = new PeriodicTimer(_options.Interval, timeProvider);

        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<IAppDbContext>();
                var removed = await RemoveExpiredAsync(db, timeProvider.GetUtcNow(), stoppingToken);
                if (removed > 0)
                {
                    logger.LogInformation("Expired refresh-token cleanup removed {Count} row(s).", removed);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break; // 正常關機。
            }
#pragma warning disable CA1031 // 背景迴圈不可因單次失敗而死；記錄後等下一輪。
            catch (Exception ex)
#pragma warning restore CA1031
            {
                logger.LogError(ex, "Expired refresh-token cleanup failed; will retry next interval.");
            }
        }
    }

    /// <summary>刪除所有到期時間早於 <paramref name="now"/> 的 refresh token，回傳刪除筆數。</summary>
    internal static Task<int> RemoveExpiredAsync(IAppDbContext db, DateTimeOffset now, CancellationToken cancellationToken) =>
        db.RefreshTokens.Where(token => token.ExpiresAt < now).ExecuteDeleteAsync(cancellationToken);
}
