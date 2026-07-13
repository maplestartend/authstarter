namespace AuthStarter.Infrastructure.Identity;

/// <summary>
/// 選配的 demo 帳號設定，繫結自 <c>Demo:SeedUser</c> 區段。供「公開 demo」部署在啟動時建立一個
/// 信箱已確認、可直接登入的示範帳號（冪等；帳號已存在即略過）。預設停用，行為不變。
/// <see cref="Password"/> 為機密——僅來自環境變數 / user-secrets，絕不從已提交的檔案取得；
/// 且必須通過既有的 Identity 密碼政策（長度 ≥ 12），否則啟動時快速失敗。
/// </summary>
public sealed class DemoSeedUserOptions
{
    public const string SectionName = "Demo:SeedUser";

    /// <summary>是否啟用 demo seed 帳號。預設 <c>false</c>（不建立任何帳號）。</summary>
    public bool Enabled { get; set; }

    /// <summary>demo 帳號的信箱（啟用時必填）。</summary>
    public string Email { get; set; } = string.Empty;

    /// <summary>demo 帳號的密碼（啟用時必填；機密，僅來自 env / user-secrets）。</summary>
    public string Password { get; set; } = string.Empty;
}
