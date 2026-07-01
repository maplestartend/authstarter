using Microsoft.Extensions.Logging;

namespace AuthStarter.Infrastructure.Email;

/// <summary>
/// 開發用的郵件傳輸器：<strong>不真的寄信</strong>，而是把信件（含確認／重設連結）寫到結構化日誌，
/// 讓本機端到端流程（註冊 → 確認 → 登入、忘記密碼 → 重設）能直接從日誌取得連結與 token。
/// </summary>
/// <remarks>
/// <strong>僅限開發環境。</strong>此傳輸器會把確認／重設 token 寫進日誌——在正式環境等同於把可重設密碼的
/// 機密外洩到日誌。因此 <see cref="EmailOptions.Provider"/> 在正式環境預設為 <see cref="EmailProvider.Smtp"/>，
/// 唯有 <c>appsettings.Development.json</c> 才覆寫為 <see cref="EmailProvider.Logging"/>。
/// </remarks>
internal sealed class LoggingEmailTransport(ILogger<LoggingEmailTransport> logger) : IEmailTransport
{
    public Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        logger.LogInformation(
            "[DEV EMAIL] 收件者={ToEmail} 主旨={Subject}\n{TextBody}",
            message.ToEmail,
            message.Subject,
            message.TextBody);

        return Task.CompletedTask;
    }
}
