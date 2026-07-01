using System.ComponentModel.DataAnnotations;

namespace AuthStarter.Api.Common.RateLimiting;

/// <summary>
/// 認證端點限流的（非機密）設定，繫結自 <c>RateLimiting:Auth</c> 區段。此 named policy
/// （<see cref="PolicyName"/>）會由 M7 的 login/refresh/reset 等端點以 <c>[EnableRateLimiting]</c> 套用。
/// 原則<strong>依來源 IP 分桶</strong>（每個 client 各有獨立時間窗），以緩解單一來源的線上暴力破解與
/// 權杖刷新濫用，同時避免單一濫用者用光全域配額而鎖死所有合法使用者。
/// </summary>
public sealed class AuthRateLimitOptions
{
    public const string SectionName = "RateLimiting:Auth";

    /// <summary>套用在認證端點上的具名限流原則名稱。</summary>
    public const string PolicyName = "auth";

    /// <summary>每個 client 在一個時間窗內允許的請求數。預設 10。</summary>
    [Range(1, int.MaxValue)]
    public int PermitLimit { get; set; } = 10;

    /// <summary>固定時間窗長度（秒）。預設 60。</summary>
    [Range(1, int.MaxValue)]
    public int WindowSeconds { get; set; } = 60;

    /// <summary>超量時的排隊數。預設 0（不排隊，直接拒絕）。</summary>
    [Range(0, int.MaxValue)]
    public int QueueLimit { get; set; }
}
