using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Options;
using MimeKit;

namespace AuthStarter.Infrastructure.Email;

/// <summary>
/// 正式用的 SMTP 郵件傳輸器（MailKit）。每次寄送都建立短命連線、認證（若有設帳密）、送出、再優雅斷線。
/// 連線／認證／送出失敗會拋例外，由呼叫端 <see cref="EmailDispatcherService"/>（背景寄信服務）以盡力而為
/// 語意捕捉並記錄——請求路徑只入列、不會走到這裡。
/// </summary>
/// <remarks>
/// MailKit 為 MIT 授權、社群公認的 .NET 郵件函式庫（BCL 的 <c>System.Net.Mail.SmtpClient</c> 已被官方標示為
/// 不建議用於新開發）。寄信已佇列化（<see cref="ChannelEmailQueue"/> + <see cref="EmailDispatcherService"/>）；
/// 佇列為記憶體內、無重試，若要保證投遞需再演進為持久化 outbox。
/// </remarks>
internal sealed class SmtpEmailTransport(IOptions<EmailOptions> options) : IEmailTransport
{
    private readonly EmailOptions _options = options.Value;

    public async Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        using var mime = new MimeMessage();
        mime.From.Add(new MailboxAddress(_options.FromName, _options.FromAddress));
        mime.To.Add(MailboxAddress.Parse(message.ToEmail));
        mime.Subject = message.Subject;
        mime.Body = new BodyBuilder { HtmlBody = message.HtmlBody, TextBody = message.TextBody }.ToMessageBody();

        var smtp = _options.Smtp;
        var socketOptions = smtp.UseStartTls ? SecureSocketOptions.StartTls : SecureSocketOptions.Auto;

        using var client = new SmtpClient();
        // MailKit 的 Timeout 是「每一步網路操作」（連線、每次讀寫）各自的逾時，預設約 120 秒：
        // 出站 SMTP 被黑洞（如 PaaS 免費方案封鎖 SMTP 埠）時，第一步就會卡滿該時間，堵住背景
        // dispatcher 與整條佇列。以設定值調低，讓失敗快速浮現到日誌。
        client.Timeout = (int)TimeSpan.FromSeconds(smtp.TimeoutSeconds).TotalMilliseconds;
        await client.ConnectAsync(smtp.Host, smtp.Port, socketOptions, cancellationToken);

        if (!string.IsNullOrEmpty(smtp.UserName))
        {
            await client.AuthenticateAsync(smtp.UserName, smtp.Password ?? string.Empty, cancellationToken);
        }

        await client.SendAsync(mime, cancellationToken);
        await client.DisconnectAsync(quit: true, cancellationToken);
    }
}
