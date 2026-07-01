using Microsoft.Extensions.Options;

namespace AuthStarter.Infrastructure.Tokens;

/// <summary>
/// 在啟動時驗證 <see cref="RefreshTokenCleanupOptions"/>（搭配 <c>ValidateOnStart</c>），把設定錯誤
/// 變成明確的快速失敗，而不是等到背景服務以非法的 <see cref="PeriodicTimer"/> 週期擲例外才崩潰。
/// 與 <see cref="JwtOptionsValidator"/> 採相同模式。
/// </summary>
internal sealed class RefreshTokenCleanupOptionsValidator : IValidateOptions<RefreshTokenCleanupOptions>
{
    public ValidateOptionsResult Validate(string? name, RefreshTokenCleanupOptions options)
    {
        // 停用時不需要有效的間隔（背景服務會直接略過）。
        if (options.Enabled && options.Interval <= TimeSpan.Zero)
        {
            return ValidateOptionsResult.Fail(
                "RefreshTokenCleanup:Interval must be greater than zero when RefreshTokenCleanup:Enabled is true.");
        }

        return ValidateOptionsResult.Success;
    }
}
