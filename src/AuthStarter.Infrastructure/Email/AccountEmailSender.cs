using AuthStarter.Application.Common.Interfaces;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace AuthStarter.Infrastructure.Email;

/// <summary>
/// <see cref="IAccountEmailSender"/> 的實作：依 <see cref="AppOptions"/> 組裝確認／重設連結與信件內容，
/// 經 <see cref="EmailSendThrottle"/>（per-收件者冷卻）後寫入<strong>持久化 outbox</strong>
/// （<see cref="IEmailOutbox"/>，內文加密落地），實際送出由 <see cref="EmailDispatcherService"/> 在背景
/// 執行。盡力而為——冷卻中靜默略過、入列失敗（DB 異常）只記錄，絕不外溢（反列舉端點能無條件回通用
/// 成功）。把「同步 SMTP 送出」換成「一筆 INSERT」後，帳號存在時的請求不再被 SMTP 的秒級延遲拖住；
/// 但此 sender 僅在帳號存在（呼叫端已取得 ticket）時才被呼叫，token 產生＋兩次 AES-GCM＋INSERT 造成的
/// <strong>毫秒級</strong>時間差仍在——與登入路徑的 dummy-hash 一樣，屬既知的殘留 timing 取捨，由認證
/// 端點的限流緩解，非完全消除。
/// </summary>
internal sealed class AccountEmailSender(
    IEmailOutbox outbox,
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

    // 入列（絕不擲例外）。刻意用 CancellationToken.None：帳號已建立、信已決定要寄，客戶端斷線不該
    // 讓信消失（也避免取消製造可量測的時間差）；實際送出的取消由背景服務的 stoppingToken 管理。
    private async Task EnqueueBestEffort(string toEmail, string subject, string html, string text, string purpose)
    {
        if (!throttle.TryAcquire(toEmail, purpose))
        {
            // 冷卻中：靜默略過（端點照樣回中性成功）。刻意不記收件者——日誌不含 PII。
            logger.LogInformation("Skipped {Purpose} email: per-recipient cooldown is active.", purpose);
            return;
        }

        try
        {
            await outbox.EnqueueAsync(new EmailMessage(toEmail, subject, html, text), purpose, CancellationToken.None);
        }
#pragma warning disable CA1031 // 盡力而為：入列失敗（DB 異常）不得外溢給呼叫端
        catch (Exception exception)
#pragma warning restore CA1031
        {
            // 模板沿用「Failed to send {Purpose} email.」——排障文件與 log 查詢不變。
            logger.LogError(exception, "Failed to send {Purpose} email.", purpose);
        }
    }
}
