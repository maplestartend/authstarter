using AuthStarter.Infrastructure.Email;
using Microsoft.Extensions.Options;

namespace AuthStarter.Infrastructure.UnitTests.Email;

/// <summary>
/// ChannelEmailQueue 的測試：有界佇列——容量內先進先出、超量丟棄（TryEnqueue 回 false，
/// 由呼叫端記 Warning），絕不阻塞請求執行緒。
/// </summary>
public sealed class ChannelEmailQueueTests
{
    private static ChannelEmailQueue Create(int capacity) =>
        new(Options.Create(new EmailOptions { QueueCapacity = capacity }));

    private static QueuedEmail Email(string to) =>
        new(new EmailMessage(to, "subject", "<p>html</p>", "text"), "email-confirmation");

    [Fact]
    public async Task Enqueued_items_are_dequeued_in_order()
    {
        var queue = Create(capacity: 10);

        Assert.True(queue.TryEnqueue(Email("a@example.com")));
        Assert.True(queue.TryEnqueue(Email("b@example.com")));

        var dequeued = new List<QueuedEmail>();
        await foreach (var item in queue.DequeueAllAsync(TestContext.Current.CancellationToken))
        {
            dequeued.Add(item);
            if (dequeued.Count == 2)
            {
                break;
            }
        }

        Assert.Equal(["a@example.com", "b@example.com"], dequeued.Select(email => email.Message.ToEmail));
    }

    [Fact]
    public void Enqueue_beyond_capacity_is_rejected_not_blocking()
    {
        var queue = Create(capacity: 2);

        Assert.True(queue.TryEnqueue(Email("1@example.com")));
        Assert.True(queue.TryEnqueue(Email("2@example.com")));

        Assert.False(queue.TryEnqueue(Email("3@example.com")));
    }
}
