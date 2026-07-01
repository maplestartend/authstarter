using System.Security.Cryptography;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace AuthStarter.Infrastructure.Tokens;

/// <summary>
/// 僅限開發環境的逃生口：當未設定 <see cref="JwtOptions.SigningKey"/> 而
/// <see cref="JwtOptions.AllowEphemeralDevelopmentKey"/> 為 <c>true</c> 時，產生一把暫時性的記憶體內 HS256
/// 金鑰，讓 <c>dotnet run</c> 在沒有機密的情況下也能啟動。簽發端與驗章端都讀取同一個（已 post-configure 的）
/// <see cref="JwtOptions"/> 實例，因此會共用這把生成的金鑰。
///
/// 之所以在 options 層（而非像 Crypto 那樣在服務建構子）生成金鑰，是因為「簽發 token 的服務」與
/// 「驗章用的 JwtBearer」這兩個獨立的取用者必須拿到同一把金鑰；把金鑰放進共享的 options 即可保證一致。
/// 此處在 <see cref="JwtOptionsValidator"/> 驗證之前執行，因此補上的金鑰能讓驗證通過。
/// </summary>
internal sealed class JwtEphemeralKeyPostConfigure(ILogger<JwtEphemeralKeyPostConfigure> logger)
    : IPostConfigureOptions<JwtOptions>
{
    private const int KeySizeBytes = 32; // HS256：256 bits

    public void PostConfigure(string? name, JwtOptions options)
    {
        if (!string.IsNullOrWhiteSpace(options.SigningKey) || !options.AllowEphemeralDevelopmentKey)
        {
            return;
        }

        options.SigningKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(KeySizeBytes));
        logger.LogWarning(
            "Jwt: no signing key configured; generated an EPHEMERAL in-memory HS256 key (kid '{KeyId}'). "
            + "Tokens issued now become invalid after a restart. Configure 'Jwt:SigningKey' for any real use.",
            options.KeyId);
    }
}
