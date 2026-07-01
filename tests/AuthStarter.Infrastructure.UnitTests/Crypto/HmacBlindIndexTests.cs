using System.Security.Cryptography;
using AuthStarter.Infrastructure.Crypto;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace AuthStarter.Infrastructure.UnitTests.Crypto;

public sealed class HmacBlindIndexTests
{
    private static HmacBlindIndex Create(string? key, bool allowEphemeral = false) =>
        new(
            Options.Create(new CryptoOptions
            {
                BlindIndexKey = key,
                AllowEphemeralDevelopmentKeys = allowEphemeral,
            }),
            NullLogger<HmacBlindIndex>.Instance);

    private static string Key32() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

    [Fact]
    public void Compute_is_deterministic_for_the_same_input()
    {
        var index = Create(Key32());

        Assert.Equal(index.Compute("alice@example.com"), index.Compute("alice@example.com"));
    }

    [Fact]
    public void Compute_returns_a_32_byte_sha256_mac()
    {
        var index = Create(Key32());

        Assert.Equal(32, index.Compute("alice@example.com").Length);
    }

    [Fact]
    public void Compute_normalizes_case_and_surrounding_whitespace()
    {
        var index = Create(Key32());

        Assert.Equal(index.Compute("alice@example.com"), index.Compute("  Alice@Example.COM "));
    }

    [Fact]
    public void Compute_differs_for_different_inputs()
    {
        var index = Create(Key32());

        Assert.NotEqual(index.Compute("alice@example.com"), index.Compute("bob@example.com"));
    }

    [Fact]
    public void Compute_differs_under_a_different_key_for_the_same_input()
    {
        var a = Create(Key32());
        var b = Create(Key32());

        Assert.NotEqual(a.Compute("alice@example.com"), b.Compute("alice@example.com"));
    }

    [Fact]
    public void Construction_throws_when_the_key_is_unset_and_ephemeral_dev_keys_are_disabled()
    {
        Assert.Throws<InvalidOperationException>(() => Create(key: null, allowEphemeral: false));
    }

    [Fact]
    public void Construction_throws_when_the_key_is_not_valid_base64()
    {
        Assert.Throws<InvalidOperationException>(() => Create(key: "not-base64-!!!"));
    }

    [Fact]
    public void Generates_an_ephemeral_key_when_unset_and_dev_keys_are_allowed()
    {
        var index = Create(key: null, allowEphemeral: true);

        Assert.Equal(32, index.Compute("alice@example.com").Length);
    }

    [Fact]
    public void Compute_matches_a_known_answer_vector()
    {
        // key = 位元組 0..31；expected = HMAC-SHA256(key, UTF8("ALICE@EXAMPLE.COM"))（正規化後的輸入）。
        // 釘住金鑰處理、正規化（trim + 轉大寫）、UTF-8 編碼，以及 HMAC-SHA256 演算法，
        // 因此若換成相同形狀的做法（例如 SHA256(key||value) 或不同的文字編碼）會明顯失敗。
        var index = Create("AAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxwdHh8=");

        var actual = Convert.ToHexString(index.Compute("  alice@example.com "));

        Assert.Equal("D5D6D682E8A233F697CB68E7EAE95D5E4423F3ED312DD340815EF018FFF3BC6B", actual);
    }

    [Fact]
    public void Compute_treats_internal_whitespace_as_significant()
    {
        var index = Create(Key32());

        Assert.NotEqual(index.Compute("a b@example.com"), index.Compute("ab@example.com"));
    }
}
