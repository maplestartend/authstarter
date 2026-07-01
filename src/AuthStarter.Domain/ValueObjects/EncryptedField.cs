namespace AuthStarter.Domain.ValueObjects;

/// <summary>
/// 一個不透明、靜態加密（encrypted-at-rest）的欄位。包裝由欄位加密器（M4）產生的序列化 AES-256-GCM 酬載
/// （<c>[version(1) | kidLen(1) | keyId(kidLen) | nonce(12) | ciphertext(..) | tag(16)]</c>）。領域層將其視為不可變的位元組區塊 —— 只有加密層理解其內部
/// 配置。透過 EF Core value converter 以 PostgreSQL <c>bytea</c> 欄位持久化。
/// </summary>
public sealed class EncryptedField : IEquatable<EncryptedField>
{
    private readonly byte[] _bytes;

    private EncryptedField(byte[] bytes) => _bytes = bytes;

    /// <summary>序列化酬載的長度（以位元組計）。</summary>
    public int Length => _bytes.Length;

    /// <summary>包裝一個已加密的酬載。陣列會被複製，使此值維持不可變。</summary>
    public static EncryptedField FromCipher(byte[] cipher)
    {
        ArgumentNullException.ThrowIfNull(cipher);
        if (cipher.Length == 0)
        {
            throw new ArgumentException("Encrypted payload must not be empty.", nameof(cipher));
        }

        return new EncryptedField((byte[])cipher.Clone());
    }

    /// <summary>序列化後的密文位元組。回傳一份副本，使呼叫端無法變更此值。</summary>
    public byte[] ToCipher() => (byte[])_bytes.Clone();

    public bool Equals(EncryptedField? other) =>
        other is not null && _bytes.AsSpan().SequenceEqual(other._bytes);

    public override bool Equals(object? obj) => Equals(obj as EncryptedField);

    public override int GetHashCode()
    {
        var hash = default(HashCode);
        hash.AddBytes(_bytes);
        return hash.ToHashCode();
    }
}
