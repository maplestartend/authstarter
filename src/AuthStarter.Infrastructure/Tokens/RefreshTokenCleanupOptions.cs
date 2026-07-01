namespace AuthStarter.Infrastructure.Tokens;

/// <summary>過期 refresh token 清理背景服務的（非機密）設定，繫結自 <c>RefreshTokenCleanup</c> 區段。</summary>
public sealed class RefreshTokenCleanupOptions
{
    public const string SectionName = "RefreshTokenCleanup";

    /// <summary>是否啟用背景清理。預設啟用；測試或特殊部署可關閉。</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>兩次清理之間的間隔。預設每小時一次。</summary>
    public TimeSpan Interval { get; set; } = TimeSpan.FromHours(1);
}
