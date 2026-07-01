namespace AuthStarter.Application.Common.Interfaces;

/// <summary>
/// 寄送帳號相關通知信（信箱確認、密碼重設）的 port。Application 的用例只相依此介面，實作位於
/// Infrastructure/Email——由它負責組裝連結（base URL、路徑）、信件內容（主旨／HTML／純文字），
/// 並透過底層的郵件傳輸器送出。
/// <para>
/// <strong>盡力而為（best-effort）語意</strong>：實作<em>絕不</em>把傳輸失敗往外拋——失敗只記錄日誌後吞下。
/// 這讓呼叫端（特別是「忘記密碼／重寄確認」這類<strong>反列舉</strong>端點）能無條件回傳通用成功訊息，
/// 不會因 SMTP 故障而洩漏「此信箱是否存在」或讓帳號建立流程連帶失敗。
/// </para>
/// </summary>
public interface IAccountEmailSender
{
    /// <summary>寄出信箱確認信（內含確認連結）。盡力而為，不拋例外。</summary>
    Task SendEmailConfirmationAsync(EmailConfirmationTicket ticket, CancellationToken cancellationToken);

    /// <summary>寄出密碼重設信（內含重設連結）。盡力而為，不拋例外。</summary>
    Task SendPasswordResetAsync(PasswordResetTicket ticket, CancellationToken cancellationToken);
}

/// <summary>
/// 信箱確認所需的素材：收件者與一枚<strong>已是 URL-safe</strong>的確認 token
/// （由 <see cref="IIdentityService"/> 產生並編碼，對 Application 而言為不透明字串）。
/// </summary>
/// <param name="UserId">帳號主體；會放進確認連結。</param>
/// <param name="Email">收件信箱。</param>
/// <param name="Token">不透明、URL-safe 的確認 token。</param>
public sealed record EmailConfirmationTicket(Guid UserId, string Email, string Token);

/// <summary>
/// 密碼重設所需的素材：收件者與一枚<strong>已是 URL-safe</strong>的重設 token
/// （由 <see cref="IIdentityService"/> 產生並編碼，對 Application 而言為不透明字串）。
/// </summary>
/// <param name="UserId">帳號主體。</param>
/// <param name="Email">收件信箱；會放進重設連結。</param>
/// <param name="Token">不透明、URL-safe 的重設 token。</param>
public sealed record PasswordResetTicket(Guid UserId, string Email, string Token);
