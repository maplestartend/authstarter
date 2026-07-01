namespace AuthStarter.Infrastructure.Crypto;

/// <summary>
/// 強型別的加密設定，繫結自 <c>Crypto</c> 區段。機密內容
/// （<see cref="Keys"/>、<see cref="BlindIndexKey"/>、<see cref="PasswordPepper"/>）來自
/// 環境變數 / user-secrets / KMS，絕不從已提交的檔案取得。只有非機密的調校設定
/// （<see cref="ActiveKeyId"/>、<see cref="PasswordHashing"/>）才存放於 <c>appsettings.json</c>。
/// </summary>
public sealed class CryptoOptions
{
    public const string SectionName = "Crypto";

    /// <summary>用來加密<em>新</em>資料的 key id。必須存在於 <see cref="Keys"/> 之中。</summary>
    public string ActiveKeyId { get; set; } = string.Empty;

    /// <summary>以 id 索引的資料加密金鑰（每一把皆為 base64 編碼的 32 位元組 AES-256 金鑰）。會保留
    /// 舊的 id，使得以已輪替金鑰加密的資料仍可解密。</summary>
    public Dictionary<string, string> Keys { get; set; } = new(StringComparer.Ordinal);

    /// <summary>用於 blind index 的 base64 編碼 32 位元組 HMAC key（與 <see cref="Keys"/> 各自獨立）。</summary>
    public string? BlindIndexKey { get; set; }

    /// <summary>選用的 base64 編碼、全應用程式共用的 pepper，會混入 Argon2id（一項不存放於資料庫的機密）。</summary>
    public string? PasswordPepper { get; set; }

    /// <summary>
    /// 僅限開發環境的逃生口：當未設定 <see cref="Keys"/> / <see cref="BlindIndexKey"/> 時，
    /// 於啟動時產生暫時性的記憶體內金鑰（並附帶警告），而非快速失敗。
    /// 在正式環境維持 <c>false</c>，使缺漏的機密能立即浮現。
    /// </summary>
    public bool AllowEphemeralDevelopmentKeys { get; set; }

    /// <summary>Argon2id 成本參數（非機密）。</summary>
    public PasswordHashingOptions PasswordHashing { get; set; } = new();
}

/// <summary>Argon2id 成本參數。預設值遵循 OWASP 建議（m=64 MiB、t=3、p=1）。</summary>
public sealed class PasswordHashingOptions
{
    /// <summary>記憶體成本（以 KiB 為單位）。預設 65536（= 64 MiB）。</summary>
    public int MemorySizeKib { get; set; } = 65536;

    /// <summary>時間成本（迭代/處理回合數）。預設 3。</summary>
    public int Iterations { get; set; } = 3;

    /// <summary>平行度（lanes）。預設 1。</summary>
    public int DegreeOfParallelism { get; set; } = 1;

    /// <summary>salt 長度（以位元組為單位）。預設 16。</summary>
    public int SaltSizeBytes { get; set; } = 16;

    /// <summary>衍生雜湊長度（以位元組為單位）。預設 32。</summary>
    public int HashSizeBytes { get; set; } = 32;
}
