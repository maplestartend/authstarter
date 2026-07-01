using AuthStarter.Domain.ValueObjects;

namespace AuthStarter.Domain.UnitTests.ValueObjects;

/// <summary>
/// <see cref="EncryptedField"/> 值物件的單元測試：聚焦其兩個核心保證——<strong>不可變</strong>（建立與取出都複製位元組，
/// 外部無法竄改內部酬載）與<strong>內容相等</strong>（以位元組內容而非參考判定相等，供 EF value comparer 正確比對）。
/// </summary>
public sealed class EncryptedFieldTests
{
    private static readonly byte[] SamplePayload = [1, 2, 3, 4, 5];

    [Fact]
    public void FromCipher_CopiesInput_SoLaterMutationDoesNotLeakIn()
    {
        var source = (byte[])SamplePayload.Clone();
        var field = EncryptedField.FromCipher(source);

        source[0] = 0xff; // 竄改原始陣列

        Assert.Equal(SamplePayload, field.ToCipher()); // 不受影響：建立時已複製
    }

    [Fact]
    public void ToCipher_ReturnsACopy_SoCallerCannotMutateInternalState()
    {
        var field = EncryptedField.FromCipher(SamplePayload);

        var exported = field.ToCipher();
        exported[0] = 0xff; // 竄改取出的副本

        Assert.Equal(SamplePayload, field.ToCipher()); // 內部狀態不受影響
    }

    [Fact]
    public void Length_ReflectsPayloadSize()
    {
        var field = EncryptedField.FromCipher(SamplePayload);

        Assert.Equal(SamplePayload.Length, field.Length);
    }

    [Fact]
    public void FromCipher_Null_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => EncryptedField.FromCipher(null!));
    }

    [Fact]
    public void FromCipher_Empty_Throws()
    {
        Assert.Throws<ArgumentException>(() => EncryptedField.FromCipher([]));
    }

    [Fact]
    public void Equals_SameContent_AreEqual_AndShareHashCode()
    {
        var a = EncryptedField.FromCipher(SamplePayload);
        var b = EncryptedField.FromCipher((byte[])SamplePayload.Clone());

        Assert.True(a.Equals(b));
        Assert.True(a.Equals((object)b));
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
    }

    [Fact]
    public void Equals_DifferentContent_AreNotEqual()
    {
        var a = EncryptedField.FromCipher([1, 2, 3]);
        var b = EncryptedField.FromCipher([1, 2, 4]);

        Assert.False(a.Equals(b));
    }

    [Fact]
    public void Equals_Null_IsFalse()
    {
        var field = EncryptedField.FromCipher(SamplePayload);

        Assert.False(field.Equals(null));
        Assert.False(field.Equals((object?)null));
    }
}
