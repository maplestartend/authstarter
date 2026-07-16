using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Options;
using MimeKit;

namespace AuthStarter.Infrastructure.Email;

/// <summary>
/// 正式用的 SMTP 郵件傳輸器（MailKit）。每次寄送都建立短命連線、認證（若有設帳密）、送出、再優雅斷線。
/// 連線／認證／送出失敗會拋例外，由 <see cref="AccountEmailSender"/> 以盡力而為語意捕捉並記錄。
/// </summary>
/// <remarks>
/// MailKit 為 MIT 授權、社群公認的 .NET 郵件函式庫（BCL 的 <c>System.Net.Mail.SmtpClient</c> 已被官方標示為
/// 不建議用於新開發）。正式環境若要高吞吐／可靠投遞，應改為把寄信工作佇列化、由背景服務送出；此處的同步送出
/// 對樣板與低流量情境已足夠。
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
        // 出站 SMTP 被黑洞（如 PaaS 免費方案封鎖 SMTP 埠）時，第一步就會卡滿該時間，同步寄信的
        // 請求（註冊等）跟著掛住。以設定值調低，讓失敗快速浮現到日誌。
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
