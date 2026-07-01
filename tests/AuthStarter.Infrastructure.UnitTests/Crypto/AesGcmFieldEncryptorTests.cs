using System.Security.Cryptography;
using AuthStarter.Domain.ValueObjects;
using AuthStarter.Infrastructure.Crypto;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace AuthStarter.Infrastructure.UnitTests.Crypto;

public sealed class AesGcmFieldEncryptorTests
{
    private const string Field = "AppUser.Phone";

    private static EnvelopeKeyProvider KeyRing(string activeKeyId, params string[] keyIds)
    {
        var keys = keyIds.ToDictionary(
            id => id,
            _ => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)));

        var options = Options.Create(new CryptoOptions { ActiveKeyId = activeKeyId, Keys = keys });
        return new EnvelopeKeyProvider(options, NullLogger<EnvelopeKeyProvider>.Instance);
    }

    private static AesGcmFieldEncryptor EncryptorWith(EnvelopeKeyProvider keyRing) => new(keyRing);

    [Fact]
    public void Encrypt_then_Decrypt_round_trips_the_plaintext()
    {
        var encryptor = EncryptorWith(KeyRing("k1", "k1"));

        var cipher = encryptor.Encrypt(Field, "+1-555-0100");
        var plain = encryptor.Decrypt(Field, cipher);

        Assert.Equal("+1-555-0100", plain);
    }

    [Fact]
    public void Encrypting_the_same_plaintext_twice_yields_different_ciphertext()
    {
        var encryptor = EncryptorWith(KeyRing("k1", "k1"));

        var a = encryptor.Encrypt(Field, "duplicate").ToCipher();
        var b = encryptor.Encrypt(Field, "duplicate").ToCipher();

        // 每次呼叫都使用全新的隨機 nonce => 序列化後的 payload 不同。
        Assert.NotEqual(a, b);
    }

    [Fact]
    public void Decrypting_with_a_different_field_name_throws_because_the_field_name_is_the_aad()
    {
        var encryptor = EncryptorWith(KeyRing("k1", "k1"));
        var cipher = encryptor.Encrypt("AppUser.Phone", "+1-555-0100");

        Assert.Throws<AuthenticationTagMismatchException>(
            () => encryptor.Decrypt("AppUser.Email", cipher));
    }

    [Fact]
    public void Tampering_with_the_authentication_tag_makes_decryption_throw()
    {
        var encryptor = EncryptorWith(KeyRing("k1", "k1"));
        var bytes = encryptor.Encrypt(Field, "secret value").ToCipher();

        bytes[^1] ^= 0xFF; // 最後一個位元組是 GCM tag 的一部分
        var tampered = EncryptedField.FromCipher(bytes);

        Assert.Throws<AuthenticationTagMismatchException>(() => encryptor.Decrypt(Field, tampered));
    }

    [Fact]
    public void Tampering_with_the_ciphertext_makes_decryption_throw()
    {
        var encryptor = EncryptorWith(KeyRing("k1", "k1"));
        var bytes = encryptor.Encrypt(Field, new string('x', 64)).ToCipher();

        bytes[bytes.Length / 2] ^= 0xFF; // 中間的位元組落在密文區域內
        var tampered = EncryptedField.FromCipher(bytes);

        Assert.Throws<AuthenticationTagMismatchException>(() => encryptor.Decrypt(Field, tampered));
    }

    [Fact]
    public void Decrypting_a_malformed_payload_throws_a_cryptographic_exception()
    {
        var encryptor = EncryptorWith(KeyRing("k1", "k1"));
        var garbage = EncryptedField.FromCipher([1, 2, 3]);

        Assert.Throws<CryptographicException>(() => encryptor.Decrypt(Field, garbage));
    }

    [Fact]
    public void After_rotation_old_ciphertext_decrypts_and_new_writes_use_the_new_active_key()
    {
        // 共用一組原始金鑰；兩個 provider 僅在哪一把金鑰為 active 上有所不同。
        var k1 = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        var k2 = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        var keys = new Dictionary<string, string> { ["k1"] = k1, ["k2"] = k2 };

        var beforeRotation = new EnvelopeKeyProvider(
            Options.Create(new CryptoOptions { ActiveKeyId = "k1", Keys = keys }),
            NullLogger<EnvelopeKeyProvider>.Instance);
        var afterRotation = new EnvelopeKeyProvider(
            Options.Create(new CryptoOptions { ActiveKeyId = "k2", Keys = keys }),
            NullLogger<EnvelopeKeyProvider>.Instance);

        var legacyCipher = new AesGcmFieldEncryptor(beforeRotation).Encrypt(Field, "old data");
        var encryptorAfter = new AesGcmFieldEncryptor(afterRotation);

        // 在 active 金鑰移轉至 k2 之後，舊密文（標記為 k1）仍可解密。
        Assert.Equal("old data", encryptorAfter.Decrypt(Field, legacyCipher));
    }

    [Fact]
    public void Round_trips_an_empty_string()
    {
        var encryptor = EncryptorWith(KeyRing("k1", "k1"));

        var cipher = encryptor.Encrypt(Field, string.Empty);

        Assert.Equal(string.Empty, encryptor.Decrypt(Field, cipher));
    }

    [Fact]
    public void Round_trips_unicode_and_long_text()
    {
        var encryptor = EncryptorWith(KeyRing("k1", "k1"));
        var plaintext = string.Concat(Enumerable.Repeat("日本語-emoji-🔐-", 200));

        var cipher = encryptor.Encrypt(Field, plaintext);

        Assert.Equal(plaintext, encryptor.Decrypt(Field, cipher));
    }

    [Fact]
    public void Tampering_with_the_version_byte_throws_a_cryptographic_exception()
    {
        var encryptor = EncryptorWith(KeyRing("k1", "k1"));
        var bytes = encryptor.Encrypt(Field, "v").ToCipher();

        bytes[0] ^= 0xFF; // 格式版本位元組

        Assert.Throws<CryptographicException>(() => encryptor.Decrypt(Field, EncryptedField.FromCipher(bytes)));
    }

    [Fact]
    public void Corrupting_the_key_id_to_an_unknown_id_throws_key_not_found()
    {
        var encryptor = EncryptorWith(KeyRing("k1", "k1"));
        var bytes = encryptor.Encrypt(Field, "v").ToCipher();

        bytes[2] ^= 0xFF; // kid（"k1"）的第一個位元組 -> 變成未知的 id

        Assert.Throws<KeyNotFoundException>(() => encryptor.Decrypt(Field, EncryptedField.FromCipher(bytes)));
    }

    [Fact]
    public void Rewriting_the_key_id_to_another_valid_key_fails_authentication()
    {
        var encryptor = EncryptorWith(KeyRing("k1", "k1", "k2"));
        var bytes = encryptor.Encrypt(Field, "v").ToCipher();

        bytes[3] = (byte)'2'; // kid 由 "k1" -> "k2"（另一把有效的金鑰）=> 用錯誤的金鑰解密

        Assert.Throws<AuthenticationTagMismatchException>(
            () => encryptor.Decrypt(Field, EncryptedField.FromCipher(bytes)));
    }

    [Fact]
    public void After_rotation_new_writes_are_tagged_with_the_new_active_key_id()
    {
        var k1 = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        var k2 = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

        var afterRotation = new EnvelopeKeyProvider(
            Options.Create(new CryptoOptions
            {
                ActiveKeyId = "k2",
                Keys = new Dictionary<string, string> { ["k1"] = k1, ["k2"] = k2 },
            }),
            NullLogger<EnvelopeKeyProvider>.Instance);

        var cipher = new AesGcmFieldEncryptor(afterRotation).Encrypt(Field, "new data");

        // 新密文帶有新的 active kid...
        Assert.Equal("k2", FieldCipherCodec.Deserialize(cipher.ToCipher()).KeyId);

        // ...而缺少 k2 的金鑰環無法讀取它。
        var onlyK1 = new EnvelopeKeyProvider(
            Options.Create(new CryptoOptions
            {
                ActiveKeyId = "k1",
                Keys = new Dictionary<string, string> { ["k1"] = k1 },
            }),
            NullLogger<EnvelopeKeyProvider>.Instance);

        Assert.Throws<KeyNotFoundException>(() => new AesGcmFieldEncryptor(onlyK1).Decrypt(Field, cipher));
    }

    [Fact]
    public void A_payload_one_byte_short_of_the_minimum_throws()
    {
        var encryptor = EncryptorWith(KeyRing("k1", "k1"));

        // 最小 payload = version(1) + kidLen(1) + kid(>=1) + nonce(12) + tag(16) = 31 bytes。
        var bytes = new byte[30];
        bytes[0] = 1; // 有效的 version，但比最小值少一個位元組

        Assert.Throws<CryptographicException>(() => encryptor.Decrypt(Field, EncryptedField.FromCipher(bytes)));
    }

    [Fact]
    public void A_payload_whose_key_id_length_overruns_the_buffer_throws()
    {
        var encryptor = EncryptorWith(KeyRing("k1", "k1"));

        var bytes = new byte[31];
        bytes[0] = 1;   // 有效的 version
        bytes[1] = 200; // 宣告一個 200 位元組的 kid，但 buffer 容納不下

        Assert.Throws<CryptographicException>(() => encryptor.Decrypt(Field, EncryptedField.FromCipher(bytes)));
    }
}
