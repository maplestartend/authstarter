using AuthStarter.Application.Common.Interfaces;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace AuthStarter.Infrastructure.Email;

/// <summary>
/// <see cref="IAccountEmailSender"/> 的實作：依 <see cref="AppOptions"/> 組裝確認／重設連結與信件內容，
/// 經 <see cref="EmailSendThrottle"/>（per-收件者冷卻）後<strong>入列</strong> <see cref="IEmailQueue"/>，
/// 實際送出由 <see cref="EmailDispatcherService"/> 在背景執行。盡力而為——冷卻中／佇列滿都只記錄後
/// 靜默返回，絕不外溢（反列舉端點能無條件回通用成功）；入列為同步 O(1)，「有寄信 vs 沒寄信」的
/// 回應時間差（timing side-channel）因此消失。
/// </summary>
internal sealed class AccountEmailSender(
    IEmailQueue queue,
    EmailSendThrottle throttle,
    IOptions<AppOptions> appOptions,
    ILogger<AccountEmailSender> logger) : IAccountEmailSender
{
    private readonly AppOptions _app = appOptions.Value;

    public Task SendEmailConfirmationAsync(EmailConfirmationTicket ticket, CancellationToken cancellationToken)
    {
        // token 已是 URL-safe（base64url）、userId 為 Guid，皆無需再做百分比編碼。
        var link = BuildLink(_app.EmailConfirmationPath, $"userId={ticket.UserId}&token={ticket.Token}");

        const string subject = "請確認您的電子郵件 — AuthStarter";
        var text =
            $"歡迎使用 AuthStarter！請點擊以下連結確認您的電子郵件位址：\n\n{link}\n\n若您未曾註冊本服務，請忽略這封信。";
        var html =
            $"<p>歡迎使用 AuthStarter！</p>" +
            $"<p>請點擊以下連結確認您的電子郵件位址：</p>" +
            $"<p><a href=\"{link}\">確認電子郵件</a></p>" +
            $"<p>若您未曾註冊本服務，請忽略這封信。</p>";

        return EnqueueBestEffort(ticket.Email, subject, html, text, "email-confirmation");
    }

    public Task SendPasswordResetAsync(PasswordResetTicket ticket, CancellationToken cancellationToken)
    {
        // email 進查詢字串需做百分比編碼；token 已是 URL-safe。
        var link = BuildLink(
            _app.PasswordResetPath,
            $"email={Uri.EscapeDataString(ticket.Email)}&token={ticket.Token}");

        const string subject = "重設您的密碼 — AuthStarter";
        var text =
            $"我們收到了重設您 AuthStarter 密碼的請求。請點擊以下連結設定新密碼（連結將於一小時後失效）：\n\n{link}\n\n若您未曾要求重設密碼，請忽略這封信，您的密碼不會有任何變更。";
        var html =
            $"<p>我們收到了重設您 AuthStarter 密碼的請求。</p>" +
            $"<p>請點擊以下連結設定新密碼（連結將於一小時後失效）：</p>" +
            $"<p><a href=\"{link}\">重設密碼</a></p>" +
            $"<p>若您未曾要求重設密碼，請忽略這封信，您的密碼不會有任何變更。</p>";

        return EnqueueBestEffort(ticket.Email, subject, html, text, "password-reset");
    }

    private string BuildLink(string path, string query)
    {
        var baseUrl = _app.PublicBaseUrl.TrimEnd('/');
        return $"{baseUrl}{path}?{query}";
    }

    // 入列（同步、絕不擲例外）。呼叫端傳入的 CancellationToken 不再使用：入列是 O(1) 記憶體操作，
    // 且取消「已決定要寄」的信只會製造時間差；實際送出的取消由背景服務的 stoppingToken 管理。
    private Task EnqueueBestEffort(string toEmail, string subject, string html, string text, string purpose)
    {
        if (!throttle.TryAcquire(toEmail, purpose))
        {
            // 冷卻中：靜默略過（端點照樣回中性成功）。刻意不記收件者——日誌不含 PII。
            logger.LogInformation("Skipped {Purpose} email: per-recipient cooldown is active.", purpose);
            return Task.CompletedTask;
        }

        if (!queue.TryEnqueue(new QueuedEmail(new EmailMessage(toEmail, subject, html, text), purpose)))
        {
            logger.LogWarning("Email queue is full; dropped {Purpose} email.", purpose);
        }

        return Task.CompletedTask;
    }
}
