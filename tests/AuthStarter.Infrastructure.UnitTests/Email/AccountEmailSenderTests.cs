using AuthStarter.Application.Common.Interfaces;
using AuthStarter.Infrastructure.Email;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace AuthStarter.Infrastructure.UnitTests.Email;

/// <summary>
/// AccountEmailSender 的測試：依 AppOptions 組出正確的確認／重設連結（token 已是 URL-safe、email 需百分比編碼）
/// 後寫入持久化 outbox（實際送出由 EmailDispatcherService/Processor 負責），並驗證兩道盡力而為防線——
/// (1) per-收件者冷卻中的寄送靜默略過；(2) 入列失敗（DB 異常）不擲例外。兩者都不得把失敗外溢給呼叫端。
/// </summary>
public sealed class AccountEmailSenderTests
{
    private sealed class FakeOutbox(bool fail = false) : IEmailOutbox
    {
        public List<(EmailMessage Message, string Purpose)> Enqueued { get; } = [];

        public Task EnqueueAsync(EmailMessage message, string purpose, CancellationToken cancellationToken)
        {
            if (fail)
            {
                throw new InvalidOperationException("db down");
            }

            Enqueued.Add((message, purpose));
            return Task.CompletedTask;
        }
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

    private static AccountEmailSender Sender(FakeOutbox outbox, int cooldownSeconds = 0) => new(
        outbox, Throttle(cooldownSeconds), BuildOptions(), NullLogger<AccountEmailSender>.Instance);

    [Fact]
    public async Task SendEmailConfirmation_EnqueuesMessageWithUserIdAndTokenLink()
    {
        var outbox = new FakeOutbox();
        var sender = Sender(outbox);
        var userId = Guid.NewGuid();
        var ticket = new EmailConfirmationTicket(userId, "user@example.com", "ENC123");

        await sender.SendEmailConfirmationAsync(ticket, TestContext.Current.CancellationToken);

        var queued = Assert.Single(outbox.Enqueued);
        Assert.Equal("email-confirmation", queued.Purpose);
        var expected = $"https://app.example.com/confirm-email?userId={userId}&token=ENC123";
        Assert.Contains(expected, queued.Message.HtmlBody);
        Assert.Contains(expected, queued.Message.TextBody);
        Assert.Equal("user@example.com", queued.Message.ToEmail);
    }

    [Fact]
    public async Task SendPasswordReset_EnqueuesMessageWithEscapedEmailAndTokenLink()
    {
        var outbox = new FakeOutbox();
        var sender = Sender(outbox);
        var ticket = new PasswordResetTicket(Guid.NewGuid(), "a+b@example.com", "ENC456");

        await sender.SendPasswordResetAsync(ticket, TestContext.Current.CancellationToken);

        var queued = Assert.Single(outbox.Enqueued);
        Assert.Equal("password-reset", queued.Purpose);
        var expected =
            $"https://app.example.com/reset-password?email={Uri.EscapeDataString("a+b@example.com")}&token=ENC456";
        Assert.Contains(expected, queued.Message.HtmlBody);
        Assert.Contains(expected, queued.Message.TextBody);
    }

    [Fact]
    public async Task Send_WhenRecipientCooldownActive_SkipsSilently()
    {
        var outbox = new FakeOutbox();
        var sender = Sender(outbox, cooldownSeconds: 3600);
        var ticket = new EmailConfirmationTicket(Guid.NewGuid(), "user@example.com", "ENC");

        await sender.SendEmailConfirmationAsync(ticket, TestContext.Current.CancellationToken);
        // 冷卻中的第二封：不入列、不擲例外（呼叫端照樣回中性成功）。
        await sender.SendEmailConfirmationAsync(ticket, TestContext.Current.CancellationToken);

        Assert.Single(outbox.Enqueued);
    }

    [Fact]
    public async Task Send_WhenOutboxFails_DoesNotThrow()
    {
        var sender = Sender(new FakeOutbox(fail: true));
        var ticket = new EmailConfirmationTicket(Guid.NewGuid(), "user@example.com", "ENC");

        // 盡力而為：入列失敗（DB 異常）只記錄、不外溢——此呼叫不應拋例外。
        await sender.SendEmailConfirmationAsync(ticket, TestContext.Current.CancellationToken);
    }
}
