using AuthStarter.Application.Common.Interfaces;
using AuthStarter.Infrastructure.Email;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace AuthStarter.Infrastructure.UnitTests.Email;

/// <summary>
/// AccountEmailSender 的測試：依 AppOptions 組出正確的確認／重設連結（token 已是 URL-safe、email 需百分比編碼）
/// 後<strong>入列</strong>背景佇列（實際送出由 EmailDispatcherService 負責），並驗證兩道盡力而為防線——
/// (1) per-收件者冷卻中的寄送靜默略過；(2) 佇列滿時丟棄且不擲例外。兩者都不得把失敗外溢給呼叫端。
/// </summary>
public sealed class AccountEmailSenderTests
{
    private sealed class FakeQueue(bool accept = true) : IEmailQueue
    {
        public List<QueuedEmail> Enqueued { get; } = [];

        public bool TryEnqueue(QueuedEmail email)
        {
            if (accept)
            {
                Enqueued.Add(email);
            }

            return accept;
        }

        public IAsyncEnumerable<QueuedEmail> DequeueAllAsync(CancellationToken cancellationToken) =>
            throw new NotSupportedException("測試僅驗證入列端。");
    }

    private static IOptions<AppOptions> BuildOptions() => Options.Create(new AppOptions
    {
        PublicBaseUrl = "https://app.example.com",
        EmailConfirmationPath = "/confirm-email",
        PasswordResetPath = "/reset-password",
    });

    private static EmailSendThrottle Throttle(int cooldownSeconds) => new(
        TimeProvider.System,
        Options.Create(new EmailOptions { PerRecipientCooldownSeconds = cooldownSeconds }));

    private static AccountEmailSender Sender(FakeQueue queue, int cooldownSeconds = 0) => new(
        queue, Throttle(cooldownSeconds), BuildOptions(), NullLogger<AccountEmailSender>.Instance);

    [Fact]
    public async Task SendEmailConfirmation_EnqueuesMessageWithUserIdAndTokenLink()
    {
        var queue = new FakeQueue();
        var sender = Sender(queue);
        var userId = Guid.NewGuid();
        var ticket = new EmailConfirmationTicket(userId, "user@example.com", "ENC123");

        await sender.SendEmailConfirmationAsync(ticket, TestContext.Current.CancellationToken);

        var queued = Assert.Single(queue.Enqueued);
        Assert.Equal("email-confirmation", queued.Purpose);
        var expected = $"https://app.example.com/confirm-email?userId={userId}&token=ENC123";
        Assert.Contains(expected, queued.Message.HtmlBody);
        Assert.Contains(expected, queued.Message.TextBody);
        Assert.Equal("user@example.com", queued.Message.ToEmail);
    }

    [Fact]
    public async Task SendPasswordReset_EnqueuesMessageWithEscapedEmailAndTokenLink()
    {
        var queue = new FakeQueue();
        var sender = Sender(queue);
        var ticket = new PasswordResetTicket(Guid.NewGuid(), "a+b@example.com", "ENC456");

        await sender.SendPasswordResetAsync(ticket, TestContext.Current.CancellationToken);

        var queued = Assert.Single(queue.Enqueued);
        Assert.Equal("password-reset", queued.Purpose);
        var expected =
            $"https://app.example.com/reset-password?email={Uri.EscapeDataString("a+b@example.com")}&token=ENC456";
        Assert.Contains(expected, queued.Message.HtmlBody);
        Assert.Contains(expected, queued.Message.TextBody);
    }

    [Fact]
    public async Task Send_WhenRecipientCooldownActive_SkipsSilently()
    {
        var queue = new FakeQueue();
        var sender = Sender(queue, cooldownSeconds: 3600);
        var ticket = new EmailConfirmationTicket(Guid.NewGuid(), "user@example.com", "ENC");

        await sender.SendEmailConfirmationAsync(ticket, TestContext.Current.CancellationToken);
        // 冷卻中的第二封：不入列、不擲例外（呼叫端照樣回中性成功）。
        await sender.SendEmailConfirmationAsync(ticket, TestContext.Current.CancellationToken);

        Assert.Single(queue.Enqueued);
    }

    [Fact]
    public async Task Send_WhenQueueIsFull_DoesNotThrow()
    {
        var sender = Sender(new FakeQueue(accept: false));
        var ticket = new EmailConfirmationTicket(Guid.NewGuid(), "user@example.com", "ENC");

        // 盡力而為：佇列滿只記錄、不外溢——此呼叫不應拋例外。
        await sender.SendEmailConfirmationAsync(ticket, TestContext.Current.CancellationToken);
    }
}
