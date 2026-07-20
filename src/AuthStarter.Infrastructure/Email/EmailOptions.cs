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

    /// <summary>
    /// 同一收件信箱兩封信之間的最短間隔秒數（0 = 停用）。公開 demo 的反轟炸／反配額耗盡防線：
    /// 冷卻內的寄送被<strong>靜默略過</strong>（端點照樣回中性成功，維持反列舉）。單機記憶體實作，
    /// 多 replica 時各自計數（樣板的既知取捨）。
    /// </summary>
    public int PerRecipientCooldownSeconds { get; set; } = 60;

    /// <summary>
    /// 背景寄信佇列的容量上限。佇列滿時新信被丟棄並記 Warning——寧可掉 demo 信，也不讓寄信
    /// 阻塞請求或無限吃記憶體。
    /// </summary>
    public int QueueCapacity { get; set; } = 100;
}

/// <summary>SMTP 連線設定。</summary>
public sealed class SmtpOptions
{
    /// <summary>SMTP 主機名稱（Provider 為 Smtp 時必填）。</summary>
    public string Host { get; set; } = string.Empty;

    /// <summary>
    /// SMTP 埠（587=submission+STARTTLS、465=SSL、25=明文；多數供應商另提供 2587／2465 等替代埠，
    /// 供 25/465/587 出站被主機商封鎖的環境使用）。範圍驗證在 <see cref="EmailOptionsValidator"/>——
    /// 巢狀物件不會被 <c>ValidateDataAnnotations()</c> 驗到，屬性上的 [Range] 不生效。
    /// </summary>
    public int Port { get; set; } = 587;

    /// <summary>是否使用 STARTTLS 升級連線（埠 587 的典型設定）。</summary>
    public bool UseStartTls { get; set; } = true;

    /// <summary>SMTP 帳號（留空表示不認證，例如本機中繼）。</summary>
    public string? UserName { get; set; }

    /// <summary>SMTP 密碼（機密；僅來自 env / user-secrets / KMS）。</summary>
    public string? Password { get; set; }

    /// <summary>
    /// SMTP 對話中<strong>每一步網路操作</strong>（TCP 連線、每次讀／寫）各自的逾時秒數——非整條對話的
    /// 總上限；一次寄信含多個來回，最壞總時長為其數倍。MailKit 預設約 120 秒——當出站 SMTP 被主機商
    /// 黑洞（如 PaaS 免費方案封鎖 SMTP 埠）時，第一步連線／讀取就會卡滿該時間，堵住背景 dispatcher
    /// 與整條佇列（請求路徑只入列、不受影響）；此上限讓失敗快速浮現到日誌。
    /// </summary>
    public int TimeoutSeconds { get; set; } = 10;
}
