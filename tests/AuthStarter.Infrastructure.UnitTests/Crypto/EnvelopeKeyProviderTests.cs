using System.Security.Cryptography;
using AuthStarter.Infrastructure.Crypto;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace AuthStarter.Infrastructure.UnitTests.Crypto;

public sealed class EnvelopeKeyProviderTests
{
    private static EnvelopeKeyProvider Create(CryptoOptions options) =>
        new(Options.Create(options), NullLogger<EnvelopeKeyProvider>.Instance);

    private static string Key32() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

    [Fact]
    public void CurrentKey_returns_the_configured_active_key()
    {
        var provider = Create(new CryptoOptions
        {
            ActiveKeyId = "k2",
            Keys = new Dictionary<string, string> { ["k1"] = Key32(), ["k2"] = Key32() },
        });

        Assert.Equal("k2", provider.CurrentKey.KeyId);
        Assert.Equal(32, provider.CurrentKey.Key.Length);
    }

    [Fact]
    public void GetKey_returns_the_requested_key_by_id()
    {
        var k1 = Key32();
        var provider = Create(new CryptoOptions
        {
            ActiveKeyId = "k1",
            Keys = new Dictionary<string, string> { ["k1"] = k1 },
        });

        Assert.Equal(Convert.FromBase64String(k1), provider.GetKey("k1").Key);
    }

    [Fact]
    public void GetKey_throws_for_an_unknown_key_id()
    {
        var provider = Create(new CryptoOptions
        {
            ActiveKeyId = "k1",
            Keys = new Dictionary<string, string> { ["k1"] = Key32() },
        });

        Assert.Throws<KeyNotFoundException>(() => provider.GetKey("does-not-exist"));
    }

    [Fact]
    public void Construction_throws_when_the_active_key_id_is_absent_from_the_ring()
    {
        var options = new CryptoOptions
        {
            ActiveKeyId = "missing",
            Keys = new Dictionary<string, string> { ["k1"] = Key32() },
        };

        Assert.Throws<InvalidOperationException>(() => Create(options));
    }

    [Fact]
    public void Construction_throws_when_a_configured_key_is_not_32_bytes()
    {
        var options = new CryptoOptions
        {
            ActiveKeyId = "k1",
            Keys = new Dictionary<string, string>
            {
                ["k1"] = Convert.ToBase64String(RandomNumberGenerator.GetBytes(16)),
            },
        };

        Assert.Throws<InvalidOperationException>(() => Create(options));
    }

    [Fact]
    public void Construction_throws_when_a_configured_key_is_not_valid_base64()
    {
        var options = new CryptoOptions
        {
            ActiveKeyId = "k1",
            Keys = new Dictionary<string, string> { ["k1"] = "not-base64-!!!" },
        };

        Assert.Throws<InvalidOperationException>(() => Create(options));
    }

    [Fact]
    public void Construction_throws_when_no_keys_are_configured_and_ephemeral_dev_keys_are_disabled()
    {
        var options = new CryptoOptions
        {
            ActiveKeyId = "k1",
            Keys = new Dictionary<string, string>(),
            AllowEphemeralDevelopmentKeys = false,
        };

        Assert.Throws<InvalidOperationException>(() => Create(options));
    }

    [Fact]
    public void Generates_an_ephemeral_active_key_when_none_configured_and_dev_keys_are_allowed()
    {
        var provider = Create(new CryptoOptions
        {
            ActiveKeyId = "k1",
            Keys = new Dictionary<string, string>(),
            AllowEphemeralDevelopmentKeys = true,
        });

        Assert.Equal("k1", provider.CurrentKey.KeyId);
        Assert.Equal(32, provider.CurrentKey.Key.Length);
    }
}
