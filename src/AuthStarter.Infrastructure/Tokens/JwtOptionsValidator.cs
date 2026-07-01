using Microsoft.Extensions.Options;

namespace AuthStarter.Infrastructure.Tokens;

/// <summary>
/// 在主機啟動時驗證 <see cref="JwtOptions"/>（搭配 <c>ValidateOnStart</c>），讓設定錯誤的部署快速失敗，
/// 而不是在第一個簽發／驗章權杖的請求才出錯。此驗證器在 <see cref="JwtEphemeralKeyPostConfigure"/>
/// 之後執行，因此於開發環境補上的暫時性金鑰能順利通過；正式環境若缺金鑰則會在此中止啟動。
/// </summary>
internal sealed class JwtOptionsValidator : IValidateOptions<JwtOptions>
{
    public ValidateOptionsResult Validate(string? name, JwtOptions options)
    {
        var failures = new List<string>();

        if (string.IsNullOrWhiteSpace(options.Issuer))
        {
            failures.Add("Jwt:Issuer is required.");
        }

        if (string.IsNullOrWhiteSpace(options.Audience))
        {
            failures.Add("Jwt:Audience is required.");
        }

        if (string.IsNullOrWhiteSpace(options.KeyId))
        {
            failures.Add("Jwt:KeyId is required.");
        }

        if (options.AccessTokenMinutes is < 1 or > 1440)
        {
            failures.Add("Jwt:AccessTokenMinutes must be between 1 and 1440.");
        }

        if (options.RefreshTokenDays is < 1 or > 365)
        {
            failures.Add("Jwt:RefreshTokenDays must be between 1 and 365.");
        }

        // 與 JwtOptions 上的 [Range(1,60)] 一致：MFA 暫時權杖壽命誤設（0／負值會使權杖一簽即過期而癱瘓 2FA 登入，
        // 過大則削弱「刻意短命」的安全屬性）須在啟動時快速失敗，而非運行時靜默出錯。
        if (options.TwoFactorTokenMinutes is < 1 or > 60)
        {
            failures.Add("Jwt:TwoFactorTokenMinutes must be between 1 and 60.");
        }

        if (!JwtSigningKey.TryDecode(options.SigningKey, out _, out var keyError))
        {
            failures.Add(keyError);
        }

        return failures.Count > 0
            ? ValidateOptionsResult.Fail(failures)
            : ValidateOptionsResult.Success;
    }
}
