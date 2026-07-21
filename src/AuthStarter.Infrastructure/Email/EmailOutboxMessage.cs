using AuthStarter.Domain.ValueObjects;

namespace AuthStarter.Infrastructure.Email;

/// <summary>
/// 持久化寄信 outbox 的一列：一封待送（或已送／已放棄）的信。信件內文（HTML／純文字）以
/// <see cref="EncryptedField"/>（AES-256-GCM）靜態加密——確認／重設連結內含可用的 token，
/// 絕不明文落盤（AAD 見 <see cref="EmailOutboxFields"/>）。生命週期由 <see cref="EmailOutboxProcessor"/>
/// 驅動：取件（含租約）→ 送出 → 標記 <see cref="SentAt"/>；失敗依退避排程重試，達
/// <see cref="EmailOutboxProcessor.MaxAttempts"/> 後放棄（列保留一段時間供鑑識）。
/// </summary>
internal sealed class EmailOutboxMessage
{
    public Guid Id { get; set; }

    public string ToEmail { get; set; } = string.Empty;

    public string Subject { get; set; } = string.Empty;

    public EncryptedField HtmlBody { get; set; } = null!;

    public EncryptedField TextBody { get; set; } = null!;

    /// <summary>用途標記（<c>email-confirmation</c>／<c>password-reset</c>），僅供日誌與排查。</summary>
    public string Purpose { get; set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>已嘗試送出的次數（取件當下即遞增——行程中途死亡也算一次嘗試）。</summary>
    public int AttemptCount { get; set; }

    /// <summary>下次允許取件的時間：取件時被推進為租約到期時間、失敗時被推進為退避後的重試時間。</summary>
    public DateTimeOffset NextAttemptAt { get; set; }

    public DateTimeOffset? SentAt { get; set; }

    /// <summary>最近一次失敗的摘要（例外型別＋訊息，截斷）；成功送出後清空。</summary>
    public string? LastError { get; set; }
}

/// <summary>
/// outbox 加密欄位的 AAD 名稱。綁定<strong>欄位名＋列身分（Id）</strong>：密文既不可搬到別的欄位，
/// 也不可搬到別的列——否則具 DB 寫入權者可把受害者待送的重設信密文複製到自己那列（ToEmail 指向自己），
/// 把含可用 token 的連結騙寄到攻擊者信箱。故 Id 必須在加密前就決定（見 <see cref="EmailOutbox"/>）。
/// </summary>
internal static class EmailOutboxFields
{
    public static string HtmlBody(Guid id) => $"email_outbox.html_body:{id}";

    public static string TextBody(Guid id) => $"email_outbox.text_body:{id}";
}
