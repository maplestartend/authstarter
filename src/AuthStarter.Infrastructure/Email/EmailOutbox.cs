using System.Threading.Channels;
using AuthStarter.Application.Common.Interfaces;
using AuthStarter.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;

namespace AuthStarter.Infrastructure.Email;

/// <summary>
/// 持久化寄信 outbox 的入列端：<see cref="AccountEmailSender"/> 寫入、<see cref="EmailOutboxProcessor"/>
/// （經 <see cref="EmailDispatcherService"/>）取件送出。入列即落地（同步一筆 INSERT），信件內文以
/// AES-GCM 加密後儲存；應用程式重啟不再丟信——這是先前記憶體 Channel 佇列的持久化演進。
/// </summary>
internal interface IEmailOutbox
{
    Task EnqueueAsync(EmailMessage message, string purpose, CancellationToken cancellationToken);
}

/// <summary>
/// <see cref="IEmailOutbox"/> 的 EF Core 實作。Singleton（<see cref="AccountEmailSender"/> 是 Singleton），
/// 每次入列自建一個 DI scope 取得 DbContext；寫入成功後喚醒背景 dispatcher（<see cref="EmailOutboxSignal"/>），
/// 讓信在毫秒級被送出而不用等下一輪輪詢。
/// </summary>
internal sealed class EmailOutbox(
    IServiceScopeFactory scopeFactory,
    IFieldEncryptor fieldEncryptor,
    TimeProvider timeProvider,
    EmailOutboxSignal signal) : IEmailOutbox
{
    public async Task EnqueueAsync(EmailMessage message, string purpose, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        // 主鍵在此就決定（而非交給 EF 的 ValueGenerator），好讓它能綁進內文加密的 AAD——列身分成為
        // 密文的一部分，密文無法被搬到別的列。與 UuidV7ValueGenerator 一樣用 UUIDv7（時間排序）。
        var id = Guid.CreateVersion7();
        var row = new EmailOutboxMessage
        {
            Id = id,
            ToEmail = message.ToEmail,
            Subject = message.Subject,
            // 內文含確認／重設連結（可用的 token）——靜態加密，DB dump 拿不到可點的連結。
            HtmlBody = fieldEncryptor.Encrypt(EmailOutboxFields.HtmlBody(id), message.HtmlBody),
            TextBody = fieldEncryptor.Encrypt(EmailOutboxFields.TextBody(id), message.TextBody),
            Purpose = purpose,
            CreatedAt = now,
            NextAttemptAt = now, // 立即可取件
        };

        await using var scope = scopeFactory.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        context.EmailOutbox.Add(row);
        await context.SaveChangesAsync(cancellationToken);

        signal.Notify();
    }
}

/// <summary>
/// 入列端喚醒背景 dispatcher 的訊號（無界、僅作 wake-up，不攜帶資料——資料的真相在 DB）。
/// </summary>
internal sealed class EmailOutboxSignal
{
    private readonly Channel<byte> _channel = Channel.CreateUnbounded<byte>(
        new UnboundedChannelOptions { SingleReader = true });

    public void Notify() => _channel.Writer.TryWrite(0);

    /// <summary>等待喚醒訊號或逾時（輪詢下限——重試排程與其他 replica 的工作靠它撿起）。</summary>
    public async Task WaitAsync(TimeSpan timeout, CancellationToken cancellationToken)
    {
        using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutSource.CancelAfter(timeout);
        try
        {
            await _channel.Reader.WaitToReadAsync(timeoutSource.Token);
            while (_channel.Reader.TryRead(out _))
            {
                // 清空累積的訊號：一次處理循環涵蓋所有已入列的信。
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // 逾時＝正常的輪詢節拍。
        }
    }
}
