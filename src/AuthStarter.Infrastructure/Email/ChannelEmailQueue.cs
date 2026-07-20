using System.Threading.Channels;
using Microsoft.Extensions.Options;

namespace AuthStarter.Infrastructure.Email;

/// <summary>一封排入背景寄送的信件；<paramref name="Purpose"/> 僅供失敗日誌（無 PII）。</summary>
/// <param name="Message">組裝完成的信件內容。</param>
/// <param name="Purpose">用途標記（如 <c>email-confirmation</c>／<c>password-reset</c>）。</param>
internal sealed record QueuedEmail(EmailMessage Message, string Purpose);

/// <summary>
/// 背景寄信佇列的抽象：<see cref="AccountEmailSender"/> 入列、<see cref="EmailDispatcherService"/> 出列。
/// 入列絕不阻塞——佇列滿即回 false，由呼叫端記 Warning 後丟棄（盡力而為語意）。
/// </summary>
internal interface IEmailQueue
{
    bool TryEnqueue(QueuedEmail email);

    IAsyncEnumerable<QueuedEmail> DequeueAllAsync(CancellationToken cancellationToken);
}

/// <summary>
/// <see cref="IEmailQueue"/> 的 Channel 實作：容量取自 <see cref="EmailOptions.QueueCapacity"/> 的有界
/// 佇列，單一背景讀者。把寄信搬離請求執行緒有兩個目的：(1) 註冊等端點不再被 SMTP 拖慢或掛住；
/// (2) 消除「有寄信 vs 沒寄信」的回應時間差（timing side-channel），讓反列舉在時間維度也成立。
/// </summary>
internal sealed class ChannelEmailQueue(IOptions<EmailOptions> options) : IEmailQueue
{
    private readonly Channel<QueuedEmail> _channel = Channel.CreateBounded<QueuedEmail>(
        new BoundedChannelOptions(options.Value.QueueCapacity)
        {
            SingleReader = true,
            FullMode = BoundedChannelFullMode.Wait, // 滿時 TryWrite 回 false（非同步等待永不使用）
        });

    public bool TryEnqueue(QueuedEmail email) => _channel.Writer.TryWrite(email);

    public IAsyncEnumerable<QueuedEmail> DequeueAllAsync(CancellationToken cancellationToken) =>
        _channel.Reader.ReadAllAsync(cancellationToken);
}
