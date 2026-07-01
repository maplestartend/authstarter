namespace AuthStarter.Infrastructure.Email;

/// <summary>一封要寄出的信件（傳輸層 DTO）。內容（連結、措辭）由 <see cref="AccountEmailSender"/> 組好後傳入。</summary>
/// <param name="ToEmail">收件信箱。</param>
/// <param name="Subject">主旨。</param>
/// <param name="HtmlBody">HTML 內文。</param>
/// <param name="TextBody">純文字內文（多用戶端 fallback）。</param>
internal sealed record EmailMessage(string ToEmail, string Subject, string HtmlBody, string TextBody);

/// <summary>
/// 底層郵件傳輸器：實際把一封 <see cref="EmailMessage"/> 送出去。屬 Infrastructure 內部抽象（不對 Application 公開），
/// 有開發用的 <see cref="LoggingEmailTransport"/> 與正式用的 <see cref="SmtpEmailTransport"/> 兩種實作，
/// 由 <c>Email:Provider</c> 設定選擇。傳輸失敗可拋例外，由 <see cref="AccountEmailSender"/> 以盡力而為語意吞下。
/// </summary>
internal interface IEmailTransport
{
    Task SendAsync(EmailMessage message, CancellationToken cancellationToken);
}
