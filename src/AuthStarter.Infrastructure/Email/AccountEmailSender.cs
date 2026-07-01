using AuthStarter.Application.Common.Interfaces;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace AuthStarter.Infrastructure.Email;

/// <summary>
/// <see cref="IAccountEmailSender"/> 的實作：依 <see cref="AppOptions"/> 組裝確認／重設連結與信件內容，
/// 再交給底層的 <see cref="IEmailTransport"/> 送出。實作<strong>盡力而為</strong>——任何傳輸失敗只記錄日誌後吞下，
/// 絕不外溢（讓反列舉端點能無條件回通用成功、且不讓寄信故障拖垮帳號建立）。
/// </summary>
internal sealed class AccountEmailSender(
    IEmailTransport transport,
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

        return SendBestEffortAsync(ticket.Email, subject, html, text, "email-confirmation", cancellationToken);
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

        return SendBestEffortAsync(ticket.Email, subject, html, text, "password-reset", cancellationToken);
    }

    private string BuildLink(string path, string query)
    {
        var baseUrl = _app.PublicBaseUrl.TrimEnd('/');
        return $"{baseUrl}{path}?{query}";
    }

    private async Task SendBestEffortAsync(
        string toEmail, string subject, string html, string text, string purpose, CancellationToken cancellationToken)
    {
        try
        {
            await transport.SendAsync(new EmailMessage(toEmail, subject, html, text), cancellationToken);
        }
#pragma warning disable CA1031 // 盡力而為：任何傳輸失敗（網路、SMTP、認證、甚至取消）都不得外溢給呼叫端
        catch (Exception exception)
#pragma warning restore CA1031
        {
            // 刻意不記錄任何 PII（收件信箱／連結／token 皆不入日誌）；僅記錄用途以利排查，與全站「日誌不含 PII」原則一致。
            logger.LogError(exception, "Failed to send {Purpose} email.", purpose);
        }
    }
}
