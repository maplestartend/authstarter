using System.ComponentModel.DataAnnotations;

namespace AuthStarter.Infrastructure.Email;

/// <summary>郵件傳輸器的選擇。</summary>
public enum EmailProvider
{
    /// <summary>開發用：不真的寄信，把信件（含連結）寫到日誌，方便本機端到端流程取得確認／重設連結。</summary>
    Logging = 0,

    /// <summary>正式用：透過 SMTP（MailKit）寄送。</summary>
    Smtp = 1,
}

/// <summary>
/// 郵件設定，繫結自 <c>Email</c> 區段。非機密設定（provider、寄件者、SMTP 主機／埠）放 <c>appsettings.json</c>；
/// SMTP 密碼為機密，僅來自環境變數 / user-secrets / KMS，絕不從已提交的檔案取得。
/// 正式環境預設 <see cref="EmailProvider.Smtp"/>，缺 SMTP 主機時於啟動快速失敗；開發環境覆寫為
/// <see cref="EmailProvider.Logging"/>。
/// </summary>
public sealed class EmailOptions
{
    public const string SectionName = "Email";

    /// <summary>使用哪種傳輸器。</summary>
    public EmailProvider Provider { get; set; } = EmailProvider.Smtp;

    /// <summary>寄件者信箱。</summary>
    [Required]
    [EmailAddress]
    public string FromAddress { get; set; } = "no-reply@authstarter.local";

    /// <summary>寄件者顯示名稱。</summary>
    public string FromName { get; set; } = "AuthStarter";

    /// <summary>SMTP 連線設定（僅在 <see cref="Provider"/> 為 <see cref="EmailProvider.Smtp"/> 時使用）。</summary>
    public SmtpOptions Smtp { get; set; } = new();
}

/// <summary>SMTP 連線設定。</summary>
public sealed class SmtpOptions
{
    /// <summary>SMTP 主機名稱（Provider 為 Smtp 時必填）。</summary>
    public string Host { get; set; } = string.Empty;

    /// <summary>SMTP 埠（587=submission+STARTTLS、465=SSL、25=明文）。</summary>
    [Range(1, 65535)]
    public int Port { get; set; } = 587;

    /// <summary>是否使用 STARTTLS 升級連線（埠 587 的典型設定）。</summary>
    public bool UseStartTls { get; set; } = true;

    /// <summary>SMTP 帳號（留空表示不認證，例如本機中繼）。</summary>
    public string? UserName { get; set; }

    /// <summary>SMTP 密碼（機密；僅來自 env / user-secrets / KMS）。</summary>
    public string? Password { get; set; }
}
