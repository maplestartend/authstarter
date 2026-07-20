using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace AuthStarter.Infrastructure.Email;

/// <summary>
/// 背景寄信服務：從 <see cref="IEmailQueue"/> 逐封取出交給 <see cref="IEmailTransport"/> 送出。
/// 單封失敗（網路、SMTP 拒收、認證）只記 Error（模板沿用 <c>Failed to send {Purpose} email.</c>，
/// 排障文件不變）後繼續下一封——盡力而為語意從請求路徑搬到這裡，一次失敗不重試、不停止服務。
/// 停機時由 host 取消 <c>stoppingToken</c>，佇列中未送出的信隨之丟棄（demo 樣板的既知取捨；
/// 要保證投遞需改為持久化 outbox）。
/// </summary>
internal sealed class EmailDispatcherService(
    IEmailQueue queue,
    IEmailTransport transport,
    ILogger<EmailDispatcherService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var email in queue.DequeueAllAsync(stoppingToken))
        {
            try
            {
                await transport.SendAsync(email.Message, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                throw; // 停機：讓 BackgroundService 正常結束
            }
#pragma warning disable CA1031 // 盡力而為：任何傳輸失敗都不得停止背景服務
            catch (Exception exception)
#pragma warning restore CA1031
            {
                // 刻意不記錄任何 PII（收件信箱／連結／token 皆不入日誌），與全站原則一致。
                logger.LogError(exception, "Failed to send {Purpose} email.", email.Purpose);
            }
        }
    }
}
