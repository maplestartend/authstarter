using System.Security.Cryptography;
using System.Text;
using AuthStarter.Application.Common.Interfaces;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace AuthStarter.Infrastructure.Crypto;

/// <summary>
/// 對正規化後的值計算帶金鑰的 HMAC-SHA256 blind index，讓針對原本不透明的 AES-GCM 欄位能進行精確比對查詢。
/// 該值會先轉為大寫並去除前後空白，使比對不分大小寫且忽略前後空白（例如 email）。此金鑰與欄位加密金鑰彼此獨立。
/// </summary>
internal sealed class HmacBlindIndex : IBlindIndex
{
    private const int KeySizeBytes = 32;

    private readonly byte[] _key;

    public HmacBlindIndex(IOptions<CryptoOptions> options, ILogger<HmacBlindIndex> logger) =>
        _key = ResolveKey(options.Value, logger);

    public byte[] Compute(string value)
    {
        ArgumentNullException.ThrowIfNull(value);

        // 轉為大寫（依 CA1308 / 微軟建議）純粹作為內部正規化；其結果是不透明的。
        var normalized = value.Trim().ToUpperInvariant();
        return HMACSHA256.HashData(_key, Encoding.UTF8.GetBytes(normalized));
    }

    private static byte[] ResolveKey(CryptoOptions config, ILogger logger)
    {
        if (string.IsNullOrWhiteSpace(config.BlindIndexKey))
        {
            if (!config.AllowEphemeralDevelopmentKeys)
            {
                throw new InvalidOperationException(
                    "No blind-index key is configured. Provide 'Crypto:BlindIndexKey' from a secret store, "
                    + "or set 'Crypto:AllowEphemeralDevelopmentKeys' for local development only.");
            }

            logger.LogWarning(
                "Crypto: no blind-index key configured; generated an EPHEMERAL in-memory HMAC key. "
                + "Blind-index lookups will not survive a restart. Configure 'Crypto:BlindIndexKey' for any real use.");
            return RandomNumberGenerator.GetBytes(KeySizeBytes);
        }

        byte[] key;
        try
        {
            key = Convert.FromBase64String(config.BlindIndexKey);
        }
        catch (FormatException ex)
        {
            throw new InvalidOperationException("Crypto:BlindIndexKey must be valid base64.", ex);
        }

        if (key.Length != KeySizeBytes)
        {
            throw new InvalidOperationException(
                $"Crypto:BlindIndexKey must decode to {KeySizeBytes} bytes; got {key.Length}.");
        }

        return key;
    }
}
