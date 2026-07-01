using System.Security.Cryptography;
using System.Text;
using AuthStarter.Application.Common.Interfaces;
using AuthStarter.Domain.ValueObjects;

namespace AuthStarter.Infrastructure.Crypto;

/// <summary>
/// AES-256-GCM 欄位加密器。每次呼叫都會取用一組全新的 CSPRNG 96 位元 nonce（絕不使用計數器），並將
/// 欄位名稱繫結為 GCM 的 associated data (AAD)，使得某個密文無法被重放到另一個
/// 資料欄，並寫入 <c>[ version(1) | kidLen(1) | keyId(kidLen) | nonce(12) | ciphertext(..) | tag(16) ]</c>。解密時依嵌入的
/// id 選取金鑰，並在 authentication tag 不相符時直接讓 BCL 拋出例外 — 失敗絕不會被吞掉。
/// </summary>
/// <remarks>
/// 隨機的 96 位元 nonce 在每把金鑰約 2^32 次加密以內都是安全的（NIST SP 800-38D 的生日
/// 界限，在同一把金鑰下發生 nonce 碰撞對 GCM 而言是災難性的）。請在遠未達到此額度之前就輪替使用中的 DEK
/// （<c>Crypto:ActiveKeyId</c>）。在每次部署只用單一 DEK 的情況下，這個
/// 上限非常高，但它仍是一個需要追蹤的營運限制，而非無限。
/// </remarks>
internal sealed class AesGcmFieldEncryptor : IFieldEncryptor
{
    private readonly IKeyProvider _keyProvider;

    public AesGcmFieldEncryptor(IKeyProvider keyProvider) => _keyProvider = keyProvider;

    public EncryptedField Encrypt(string fieldName, string plaintext)
    {
        ArgumentNullException.ThrowIfNull(fieldName);
        ArgumentNullException.ThrowIfNull(plaintext);

        var key = _keyProvider.CurrentKey;
        var plainBytes = Encoding.UTF8.GetBytes(plaintext);
        var nonce = RandomNumberGenerator.GetBytes(FieldCipherCodec.NonceSize);
        var ciphertext = new byte[plainBytes.Length];
        var tag = new byte[FieldCipherCodec.TagSize];
        var associatedData = Encoding.UTF8.GetBytes(fieldName);

        using (var aes = new AesGcm(key.Key, FieldCipherCodec.TagSize))
        {
            aes.Encrypt(nonce, plainBytes, ciphertext, tag, associatedData);
        }

        var payload = FieldCipherCodec.Serialize(key.KeyId, nonce, ciphertext, tag);
        return EncryptedField.FromCipher(payload);
    }

    public string Decrypt(string fieldName, EncryptedField field)
    {
        ArgumentNullException.ThrowIfNull(fieldName);
        ArgumentNullException.ThrowIfNull(field);

        var cipher = FieldCipherCodec.Deserialize(field.ToCipher());
        var key = _keyProvider.GetKey(cipher.KeyId);
        var plainBytes = new byte[cipher.Ciphertext.Length];
        var associatedData = Encoding.UTF8.GetBytes(fieldName);

        using (var aes = new AesGcm(key.Key, FieldCipherCodec.TagSize))
        {
            // 在遭竄改／AAD 錯誤／金鑰錯誤時拋出 AuthenticationTagMismatchException — 絕不會被捕捉。
            aes.Decrypt(cipher.Nonce.Span, cipher.Ciphertext.Span, cipher.Tag.Span, plainBytes, associatedData);
        }

        return Encoding.UTF8.GetString(plainBytes);
    }
}
