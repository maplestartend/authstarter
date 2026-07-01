using System.Security.Cryptography;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace AuthStarter.Infrastructure.Crypto;

/// <summary>
/// 保存從設定載入的 data-encryption-key（DEK）金鑰環。envelope encryption 模型：在
/// 正式環境中，這些 DEK 由一把永不離開 KMS/Key Vault 的 KEK 包裹，因此
/// 輪替 KEK 時只需重新包裹小小的 DEK，而不必重新加密所有資料；此處則將
/// （已解開包裹的）DEK 以機密形式注入。每把金鑰都標記一個 <c>kid</c>，並在
/// 輪替後保留，使歷史密文仍可解密。註冊為 Singleton。
/// </summary>
internal sealed class EnvelopeKeyProvider : IKeyProvider
{
    private const int KeySizeBytes = 32; // AES-256
    private const string DefaultKeyId = "k1";

    private readonly Dictionary<string, DataKey> _keys;

    public EnvelopeKeyProvider(IOptions<CryptoOptions> options, ILogger<EnvelopeKeyProvider> logger)
    {
        var config = options.Value;
        var activeKeyId = string.IsNullOrWhiteSpace(config.ActiveKeyId) ? DefaultKeyId : config.ActiveKeyId;

        if (config.Keys.Count == 0)
        {
            if (!config.AllowEphemeralDevelopmentKeys)
            {
                throw new InvalidOperationException(
                    "No data-encryption keys are configured. Provide 'Crypto:Keys:<id>' (and 'Crypto:ActiveKeyId') "
                    + "from a secret store, or set 'Crypto:AllowEphemeralDevelopmentKeys' for local development only.");
            }

            var ephemeral = new DataKey(activeKeyId, RandomNumberGenerator.GetBytes(KeySizeBytes));
            _keys = new Dictionary<string, DataKey>(StringComparer.Ordinal) { [activeKeyId] = ephemeral };
            CurrentKey = ephemeral;
            logger.LogWarning(
                "Crypto: no data-encryption keys configured; generated an EPHEMERAL in-memory key '{KeyId}'. "
                + "Data encrypted now cannot be decrypted after a restart. Configure 'Crypto:Keys' for any real use.",
                activeKeyId);
            return;
        }

        _keys = new Dictionary<string, DataKey>(StringComparer.Ordinal);
        foreach (var (keyId, encoded) in config.Keys)
        {
            _keys[keyId] = new DataKey(keyId, DecodeKey(keyId, encoded));
        }

        if (!_keys.TryGetValue(activeKeyId, out var current))
        {
            throw new InvalidOperationException(
                $"Crypto:ActiveKeyId '{activeKeyId}' is not present in Crypto:Keys.");
        }

        CurrentKey = current;
    }

    public DataKey CurrentKey { get; }

    public DataKey GetKey(string keyId) =>
        _keys.TryGetValue(keyId, out var key)
            ? key
            : throw new KeyNotFoundException($"No data-encryption key with id '{keyId}' is configured.");

    private static byte[] DecodeKey(string keyId, string encoded)
    {
        byte[] keyBytes;
        try
        {
            keyBytes = Convert.FromBase64String(encoded);
        }
        catch (FormatException ex)
        {
            throw new InvalidOperationException($"Crypto:Keys:{keyId} is not valid base64.", ex);
        }

        if (keyBytes.Length != KeySizeBytes)
        {
            throw new InvalidOperationException(
                $"Crypto:Keys:{keyId} must decode to {KeySizeBytes} bytes (AES-256); got {keyBytes.Length}.");
        }

        return keyBytes;
    }
}
