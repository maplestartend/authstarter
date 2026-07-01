using AuthStarter.Application.Common.Interfaces;
using AuthStarter.Infrastructure.Email;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace AuthStarter.Infrastructure.UnitTests.Email;

/// <summary>
/// AccountEmailSender 的測試：依 AppOptions 組出正確的確認／重設連結（token 已是 URL-safe、email 需百分比編碼），
/// 並驗證<strong>盡力而為</strong>語意——底層傳輸失敗時不得把例外往外拋。
/// </summary>
public sealed class AccountEmailSenderTests
{
    private sealed class CapturingTransport : IEmailTransport
    {
        public EmailMessage? Last { get; private set; }

        public Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
        {
            Last = message;
            return Task.CompletedTask;
        }
    }

    private sealed class ThrowingTransport : IEmailTransport
    {
        public Task SendAsync(EmailMessage message, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("smtp down");
    }

    private static IOptions<AppOptions> BuildOptions() => Options.Create(new AppOptions
    {
        PublicBaseUrl = "https://app.example.com",
        EmailConfirmationPath = "/confirm-email",
        PasswordResetPath = "/reset-password",
    });

    [Fact]
    public async Task SendEmailConfirmation_BuildsLinkWithUserIdAndToken()
    {
        var transport = new CapturingTransport();
        var sender = new AccountEmailSender(transport, BuildOptions(), NullLogger<AccountEmailSender>.Instance);
        var userId = Guid.NewGuid();
        var ticket = new EmailConfirmationTicket(userId, "user@example.com", "ENC123");

        await sender.SendEmailConfirmationAsync(ticket, TestContext.Current.CancellationToken);

        Assert.NotNull(transport.Last);
        var expected = $"https://app.example.com/confirm-email?userId={userId}&token=ENC123";
        Assert.Contains(expected, transport.Last!.HtmlBody);
        Assert.Contains(expected, transport.Last.TextBody);
        Assert.Equal("user@example.com", transport.Last.ToEmail);
    }

    [Fact]
    public async Task SendPasswordReset_BuildsLinkWithEscapedEmailAndToken()
    {
        var transport = new CapturingTransport();
        var sender = new AccountEmailSender(transport, BuildOptions(), NullLogger<AccountEmailSender>.Instance);
        var ticket = new PasswordResetTicket(Guid.NewGuid(), "a+b@example.com", "ENC456");

        await sender.SendPasswordResetAsync(ticket, TestContext.Current.CancellationToken);

        Assert.NotNull(transport.Last);
        var expected =
            $"https://app.example.com/reset-password?email={Uri.EscapeDataString("a+b@example.com")}&token=ENC456";
        Assert.Contains(expected, transport.Last!.HtmlBody);
        Assert.Contains(expected, transport.Last.TextBody);
    }

    [Fact]
    public async Task Send_WhenTransportThrows_DoesNotThrow_BestEffort()
    {
        var sender = new AccountEmailSender(
            new ThrowingTransport(), BuildOptions(), NullLogger<AccountEmailSender>.Instance);
        var ticket = new EmailConfirmationTicket(Guid.NewGuid(), "user@example.com", "ENC");

        // 盡力而為：傳輸失敗只記錄、不外溢——此呼叫不應拋例外。
        await sender.SendEmailConfirmationAsync(ticket, TestContext.Current.CancellationToken);
    }
}
