using AuthStarter.Infrastructure.Email;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace AuthStarter.Infrastructure.UnitTests.Email;

/// <summary>
/// EmailDispatcherService 的測試：背景把佇列中的信交給傳輸器送出；單封失敗（傳輸例外）
/// 只記錄、不得讓服務停止——後續信件必須照送（盡力而為語意搬到背景後仍然成立）。
/// </summary>
public sealed class EmailDispatcherServiceTests
{
    private sealed class RecordingTransport : IEmailTransport
    {
        private readonly TaskCompletionSource _allSent = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly int _expected;
        private int _seen;

        public RecordingTransport(int expected) => _expected = expected;

        public List<string> Sent { get; } = [];

        /// <summary>收到第 N 封（含失敗的）後完成，測試等它而非 sleep。</summary>
        public Task AllSent => _allSent.Task;

        public Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
        {
            var failure = message.ToEmail.StartsWith("fail", StringComparison.Ordinal);
            if (!failure)
            {
                Sent.Add(message.ToEmail);
            }

            if (Interlocked.Increment(ref _seen) == _expected)
            {
                _allSent.SetResult();
            }

            return failure ? Task.FromException(new InvalidOperationException("smtp down")) : Task.CompletedTask;
        }
    }

    private static ChannelEmailQueue Queue() => new(Options.Create(new EmailOptions()));

    [Fact]
    public async Task Dispatches_queued_emails_to_the_transport()
    {
        var queue = Queue();
        var transport = new RecordingTransport(expected: 2);
        using var service = new EmailDispatcherService(
            queue, transport, NullLogger<EmailDispatcherService>.Instance);

        queue.TryEnqueue(new QueuedEmail(new EmailMessage("a@example.com", "s", "h", "t"), "email-confirmation"));
        queue.TryEnqueue(new QueuedEmail(new EmailMessage("b@example.com", "s", "h", "t"), "password-reset"));

        await service.StartAsync(TestContext.Current.CancellationToken);
        await transport.AllSent.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        await service.StopAsync(TestContext.Current.CancellationToken);

        Assert.Equal(["a@example.com", "b@example.com"], transport.Sent);
    }

    [Fact]
    public async Task A_failing_send_does_not_stop_later_emails()
    {
        var queue = Queue();
        var transport = new RecordingTransport(expected: 2);
        using var service = new EmailDispatcherService(
            queue, transport, NullLogger<EmailDispatcherService>.Instance);

        queue.TryEnqueue(new QueuedEmail(new EmailMessage("fail@example.com", "s", "h", "t"), "email-confirmation"));
        queue.TryEnqueue(new QueuedEmail(new EmailMessage("ok@example.com", "s", "h", "t"), "email-confirmation"));

        await service.StartAsync(TestContext.Current.CancellationToken);
        await transport.AllSent.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        await service.StopAsync(TestContext.Current.CancellationToken);

        Assert.Equal(["ok@example.com"], transport.Sent);
    }
}
