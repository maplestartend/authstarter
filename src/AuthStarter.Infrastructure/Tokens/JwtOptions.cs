using System.ComponentModel.DataAnnotations;

namespace AuthStarter.Infrastructure.Tokens;

/// <summary>
/// 強型別的 JWT 設定，繫結自 <c>Jwt</c> 區段。非機密的調校設定
/// （<see cref="Issuer"/>、<see cref="Audience"/>、<see cref="KeyId"/>、存取／refresh 權杖的存活時間）
/// 存放於 <c>appsettings.json</c>；簽章金鑰（<see cref="SigningKey"/>）為機密，僅來自環境變數 /
/// user-secrets / KMS，絕不從已提交的檔案取得。
/// </summary>
public sealed class JwtOptions
{
    public const string SectionName = "Jwt";

    /// <summary>權杖簽發者（<c>iss</c>）。簽發與驗章兩端必須一致。</summary>
    [Required]
    public string Issuer { get; set; } = string.Empty;

    /// <summary>預期的受眾（<c>aud</c>）。簽發與驗章兩端必須一致。</summary>
    [Required]
    public string Audience { get; set; } = string.Empty;

    /// <summary>
    /// HS256 簽章金鑰，採 base64 編碼（與 <c>openssl rand -base64 48</c> 的產生方式一致）。
    /// 解碼後至少需 32 位元組（256 bits）。在正式環境為必填；於本機開發時，當
    /// <see cref="AllowEphemeralDevelopmentKey"/> 為 <c>true</c> 而此值留空時，會於啟動時補上暫時性金鑰。
    /// </summary>
    public string? SigningKey { get; set; }

    /// <summary>
    /// 寫入 JWT 標頭的金鑰識別碼（<c>kid</c>）。即使目前只有單一對稱金鑰，標記 <c>kid</c> 也能讓
    /// 日後的金鑰輪替、以及「第二個服務出現時改用 RS256/ES256 + JWKS」的演進變得乾淨。
    /// </summary>
    public string KeyId { get; set; } = "hs256-default";

    /// <summary>存取權杖存活時間（分鐘）。預設 15，刻意保持短命。</summary>
    [Range(1, 1440)]
    public int AccessTokenMinutes { get; set; } = 15;

    /// <summary>refresh 權杖存活時間（天）。M6 的 refresh 服務會用到；預設 7。</summary>
    [Range(1, 365)]
    public int RefreshTokenDays { get; set; } = 7;

    /// <summary>
    /// 登入第二階段用的 MFA 暫時權杖存活時間（分鐘）。刻意短命（預設 5），縮小「通過密碼、待完成 2FA」這段空窗。
    /// </summary>
    [Range(1, 60)]
    public int TwoFactorTokenMinutes { get; set; } = 5;

    /// <summary>
    /// 僅限開發環境的逃生口：當 <see cref="SigningKey"/> 留空時，於啟動時產生暫時性的記憶體內 HS256 金鑰
    /// （並附帶警告），而非快速失敗。請僅在 <c>appsettings.Development.json</c> 設為 <c>true</c>；
    /// 正式環境維持 <c>false</c>，使缺漏的金鑰能立即浮現。
    /// 與 Crypto 的 <c>AllowEphemeralDevelopmentKeys</c> 採相同模式。
    /// </summary>
    public bool AllowEphemeralDevelopmentKey { get; set; }
}
