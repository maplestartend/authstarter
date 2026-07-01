using System.Security.Cryptography;
using AuthStarter.Infrastructure.Tokens;

namespace AuthStarter.Infrastructure.UnitTests.Tokens;

public sealed class JwtSigningKeyTests
{
    [Fact]
    public void TryDecode_accepts_a_32_byte_base64_key()
    {
        var encoded = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

        var ok = JwtSigningKey.TryDecode(encoded, out var bytes, out var error);

        Assert.True(ok);
        Assert.Equal(32, bytes.Length);
        Assert.Equal(string.Empty, error);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void TryDecode_rejects_missing_keys(string? value)
    {
        var ok = JwtSigningKey.TryDecode(value, out _, out var error);

        Assert.False(ok);
        Assert.NotEqual(string.Empty, error);
    }

    [Fact]
    public void TryDecode_rejects_invalid_base64()
    {
        var ok = JwtSigningKey.TryDecode("not-base64-!!!", out _, out var error);

        Assert.False(ok);
        Assert.Contains("base64", error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void TryDecode_rejects_a_key_shorter_than_256_bits()
    {
        var tooShort = Convert.ToBase64String(RandomNumberGenerator.GetBytes(31));

        var ok = JwtSigningKey.TryDecode(tooShort, out _, out _);

        Assert.False(ok);
    }

    [Fact]
    public void Decode_throws_on_an_invalid_key()
    {
        Assert.Throws<InvalidOperationException>(() => JwtSigningKey.Decode("too-short"));
    }
}
