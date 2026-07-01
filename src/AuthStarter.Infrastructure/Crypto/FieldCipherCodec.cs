using System.Security.Cryptography;
using System.Text;

namespace AuthStarter.Infrastructure.Crypto;

/// <summary>
/// 序列化／解析以 <c>bytea</c> 儲存、可自我描述的 AES-256-GCM 欄位酬載：
/// <c>[ version(1) | kidLen(1) | keyId(kidLen) | nonce(12) | ciphertext(..) | tag(16) ]</c>。
/// key id 會隨 ciphertext 一同攜帶，因此即使是已輪替淘汰的金鑰仍可被選用來解密。
/// 結構上格式錯誤的酬載（過短、未知的格式版本，或 kid 長度
/// 超出緩衝區範圍）會以 <see cref="CryptographicException"/> 形式回報。若酬載的 kid
/// 損毀成未知的 id，則不會在此處出現，而是稍後以金鑰查找失敗的形式浮現。
/// </summary>
internal static class FieldCipherCodec
{
    public const byte FormatVersion = 1;
    public const int NonceSize = 12; // AES-GCM 標準的 96 位元 nonce
    public const int TagSize = 16;   // AES-GCM 完整的 128 位元 tag

    private const int HeaderPrefix = 2; // version + kidLen

    public static byte[] Serialize(string keyId, ReadOnlySpan<byte> nonce, ReadOnlySpan<byte> ciphertext, ReadOnlySpan<byte> tag)
    {
        var kidBytes = Encoding.UTF8.GetBytes(keyId);
        if (kidBytes.Length is 0 or > 255)
        {
            throw new ArgumentException("Key id must serialize to 1..255 UTF-8 bytes.", nameof(keyId));
        }

        var payload = new byte[HeaderPrefix + kidBytes.Length + NonceSize + ciphertext.Length + TagSize];
        var span = payload.AsSpan();
        span[0] = FormatVersion;
        span[1] = (byte)kidBytes.Length;

        var offset = HeaderPrefix;
        kidBytes.CopyTo(span[offset..]);
        offset += kidBytes.Length;
        nonce.CopyTo(span[offset..]);
        offset += NonceSize;
        ciphertext.CopyTo(span[offset..]);
        offset += ciphertext.Length;
        tag.CopyTo(span[offset..]);

        return payload;
    }

    public static FieldCipher Deserialize(byte[] payload)
    {
        // 最小的有效酬載：header + 1 位元組的 kid + nonce + tag（ciphertext 可為空）。
        if (payload.Length < HeaderPrefix + 1 + NonceSize + TagSize || payload[0] != FormatVersion)
        {
            throw new CryptographicException("Malformed encrypted field payload.");
        }

        int kidLen = payload[1];
        var nonceOffset = HeaderPrefix + kidLen;
        if (kidLen == 0 || payload.Length < nonceOffset + NonceSize + TagSize)
        {
            throw new CryptographicException("Malformed encrypted field payload.");
        }

        var keyId = Encoding.UTF8.GetString(payload, HeaderPrefix, kidLen);
        var ciphertextOffset = nonceOffset + NonceSize;
        var ciphertextLength = payload.Length - ciphertextOffset - TagSize;

        return new FieldCipher(
            keyId,
            payload.AsMemory(nonceOffset, NonceSize),
            payload.AsMemory(ciphertextOffset, ciphertextLength),
            payload.AsMemory(payload.Length - TagSize, TagSize));
    }
}

/// <summary>已序列化欄位酬載解析後的各組成部分（為原始陣列的檢視）。</summary>
internal readonly record struct FieldCipher(
    string KeyId,
    ReadOnlyMemory<byte> Nonce,
    ReadOnlyMemory<byte> Ciphertext,
    ReadOnlyMemory<byte> Tag);
