using AuthStarter.Application.Common.Interfaces;
using AuthStarter.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace AuthStarter.Infrastructure.Email;

/// <summary>
/// outbox 的單輪處理器（Scoped；由 <see cref="EmailDispatcherService"/> 每輪建 scope 呼叫）：
/// 以「取件即租約」的原子 UPDATE 取出到期列（<c>FOR UPDATE SKIP LOCKED</c>——多 replica 不會搶到同一列，
/// 取件當下同時遞增嘗試數並把 <c>NextAttemptAt</c> 推進為租約到期，行程中途死亡由租約到期後自動重試），
/// 解密內文交給 <see cref="IEmailTransport"/>；成功標記 <c>SentAt</c>、失敗記錄後依指數退避排程重試，
/// 達 <see cref="MaxAttempts"/> 即放棄。每輪順帶清除超過保留期的已送出／已放棄列。
/// </summary>
internal sealed class EmailOutboxProcessor(
    AppDbContext context,
    IFieldEncryptor fieldEncryptor,
    IEmailTransport transport,
    TimeProvider timeProvider,
    ILogger<EmailOutboxProcessor> logger)
{
    /// <summary>放棄前的最大嘗試次數（含首次）。</summary>
    public const int MaxAttempts = 5;

    /// <summary>已送出列的保留期（觀察／除錯用，之後清除）。</summary>
    public static readonly TimeSpan SentRetention = TimeSpan.FromDays(3);

    /// <summary>已放棄列的保留期（鑑識用：LastError 留著查根因）。</summary>
    public static readonly TimeSpan FailedRetention = TimeSpan.FromDays(7);

    // 取件租約：期間內其他 replica／下一輪不會重複取件；行程死亡後最多這麼久自動恢復。
    private static readonly TimeSpan ClaimLease = TimeSpan.FromMinutes(2);

    // 每輪只取一列：租約僅需涵蓋「單封」最壞時長，不會被「整批循序寄送」拖過租約而讓另一 replica
    // 重取（dispatcher 在 processed>0 時立即續跑，吞吐不受影響）。整體仍是 at-least-once——行程在
    // 「已送出、未標記 SentAt」之間死亡時，該封會於租約到期後重寄；此為租約式 outbox 的本質取捨。
    private const int BatchSize = 1;

    /// <summary>處理一輪：回傳本輪取件（嘗試送出）的列數。</summary>
    public async Task<int> ProcessDueAsync(CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var leaseUntil = now + ClaimLease;

        // 原子取件（claim）：條件、遞增嘗試數與租約推進在同一句 UPDATE 完成；SKIP LOCKED 讓並發
        // replica 略過彼此鎖住的列（此併發語意無法在單機測試決定性重現，由 PostgreSQL 保證）。
        var claimedIds = await context.Database.SqlQuery<Guid>($"""
            UPDATE email_outbox
            SET "AttemptCount" = "AttemptCount" + 1, "NextAttemptAt" = {leaseUntil}
            WHERE "Id" IN (
                SELECT "Id" FROM email_outbox
                WHERE "SentAt" IS NULL AND "AttemptCount" < {MaxAttempts} AND "NextAttemptAt" <= {now}
                ORDER BY "NextAttemptAt"
                LIMIT {BatchSize}
                FOR UPDATE SKIP LOCKED)
            RETURNING "Id"
            """).ToListAsync(cancellationToken);

        if (claimedIds.Count > 0)
        {
            var messages = await context.EmailOutbox.AsNoTracking()
                .Where(message => claimedIds.Contains(message.Id))
                .ToListAsync(cancellationToken);

            foreach (var message in messages)
            {
                await SendOneAsync(message, cancellationToken);
            }
        }

        await PurgeExpiredAsync(now, cancellationToken);
        return claimedIds.Count;
    }

    private async Task SendOneAsync(EmailOutboxMessage message, CancellationToken cancellationToken)
    {
        try
        {
            var plain = new EmailMessage(
                message.ToEmail,
                message.Subject,
                fieldEncryptor.Decrypt(EmailOutboxFields.HtmlBody(message.Id), message.HtmlBody),
                fieldEncryptor.Decrypt(EmailOutboxFields.TextBody(message.Id), message.TextBody));
            await transport.SendAsync(plain, cancellationToken);

            // 送出已是不可逆的外部副作用：SentAt 標記用 None 而非 stoppingToken，讓「優雅停機」剛好
            // 落在送出與標記之間時不被取消（否則租約到期會重寄）。真正的 crash 仍可能重寄（at-least-once）。
            var sentAt = timeProvider.GetUtcNow();
            await context.EmailOutbox.Where(row => row.Id == message.Id)
                .ExecuteUpdateAsync(
                    set => set.SetProperty(row => row.SentAt, sentAt).SetProperty(row => row.LastError, (string?)null),
                    CancellationToken.None);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw; // 停機：租約到期後由下一輪（或另一 replica）重試
        }
#pragma warning disable CA1031 // 盡力而為：單封失敗（傳輸、解密）不得中斷整輪；記錄後依退避重試
        catch (Exception exception)
#pragma warning restore CA1031
        {
            // 模板沿用「Failed to send {Purpose} email.」——排障文件與 log 查詢不變。不主動記收件者，
            // 但傳輸例外訊息（如 SMTP 「550 <addr>: rejected」）可能夾帶收件位址——這是既知取捨，
            // 與「日誌不含 PII」的目標在傳輸層例外上無法完全保證。
            logger.LogError(exception, "Failed to send {Purpose} email.", message.Purpose);
            if (message.AttemptCount >= MaxAttempts)
            {
                logger.LogError(
                    "Giving up on a {Purpose} email after {Attempts} attempts.", message.Purpose, message.AttemptCount);
            }

            // 指數退避：2^attempt 分鐘（2、4、8、16 分鐘）。LastError 只留摘要（截斷；DB 內部欄位）。
            var retryAt = timeProvider.GetUtcNow() + TimeSpan.FromMinutes(Math.Pow(2, message.AttemptCount));
            var error = $"{exception.GetType().Name}: {exception.Message}";
            var truncated = error.Length <= 1000 ? error : error[..1000];
            await context.EmailOutbox.Where(row => row.Id == message.Id)
                .ExecuteUpdateAsync(
                    set => set.SetProperty(row => row.NextAttemptAt, retryAt).SetProperty(row => row.LastError, truncated),
                    cancellationToken);
        }
    }

    private async Task PurgeExpiredAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        var sentBefore = now - SentRetention;
        var failedBefore = now - FailedRetention;
        await context.EmailOutbox
            .Where(row =>
                (row.SentAt != null && row.SentAt < sentBefore) ||
                (row.SentAt == null && row.AttemptCount >= MaxAttempts && row.NextAttemptAt < failedBefore))
            .ExecuteDeleteAsync(cancellationToken);
    }
}
