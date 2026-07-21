using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace AuthStarter.Infrastructure.Email;

/// <summary>
/// 背景寄信服務：驅動 <see cref="EmailOutboxProcessor"/> 的迴圈——入列訊號（<see cref="EmailOutboxSignal"/>）
/// 一到立即處理，否則以固定節拍輪詢（撿起退避重試與其他 replica 留下的到期件）。每輪一個 DI scope
/// （DbContext 為 scoped）。單輪整體失敗（如 DB 暫時不可用）記錄後照節拍重試，不讓服務停止；
/// 個別信件的失敗／退避由 processor 處理。
/// </summary>
internal sealed class EmailDispatcherService(
    IServiceScopeFactory scopeFactory,
    EmailOutboxSignal signal,
    ILogger<EmailDispatcherService> logger) : BackgroundService
{
    // 輪詢節拍：無訊號時最久這麼久檢查一次到期的重試件。
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(15);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var processed = 0;
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var processor = scope.ServiceProvider.GetRequiredService<EmailOutboxProcessor>();
                processed = await processor.ProcessDueAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return; // 停機
            }
#pragma warning disable CA1031 // 整輪失敗（DB 斷線等）不得停止背景服務；記錄後照節拍重試
            catch (Exception exception)
#pragma warning restore CA1031
            {
                logger.LogError(exception, "Email outbox processing cycle failed; retrying on the next poll.");
            }

            if (processed > 0)
            {
                continue; // 還有件在排隊的可能性高：立刻再跑一輪直到清空
            }

            await signal.WaitAsync(PollInterval, stoppingToken);
        }
    }
}
