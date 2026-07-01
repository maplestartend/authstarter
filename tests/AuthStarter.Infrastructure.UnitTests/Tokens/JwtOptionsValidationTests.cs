using System.Security.Cryptography;
using AuthStarter.Infrastructure.Tokens;
using Microsoft.Extensions.Logging.Abstractions;

namespace AuthStarter.Infrastructure.UnitTests.Tokens;

public sealed class JwtOptionsValidationTests
{
    private static string Key32() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

    private static JwtOptions Valid() => new()
    {
        Issuer = "https://issuer.test",
        Audience = "audience.test",
        KeyId = "kid",
        SigningKey = Key32(),
        AccessTokenMinutes = 15,
        RefreshTokenDays = 7,
    };

    [Fact]
    public void Validator_passes_for_a_complete_configuration()
    {
        var result = new JwtOptionsValidator().Validate(null, Valid());

        Assert.True(result.Succeeded);
    }

    [Fact]
    public void Validator_fails_when_signing_key_is_missing()
    {
        var options = Valid();
        options.SigningKey = null;

        var result = new JwtOptionsValidator().Validate(null, options);

        Assert.True(result.Failed);
    }

    [Fact]
    public void Validator_fails_when_issuer_is_missing()
    {
        var options = Valid();
        options.Issuer = "";

        var result = new JwtOptionsValidator().Validate(null, options);

        Assert.True(result.Failed);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1441)]
    public void Validator_fails_for_out_of_range_access_lifetime(int minutes)
    {
        var options = Valid();
        options.AccessTokenMinutes = minutes;

        var result = new JwtOptionsValidator().Validate(null, options);

        Assert.True(result.Failed);
    }

    [Theory]
    [InlineData(0)]    // 一簽即過期 → 癱瘓 2FA 登入
    [InlineData(-1)]   // 負值同理
    [InlineData(61)]   // 過長 → 削弱「刻意短命」
    public void Validator_fails_for_out_of_range_two_factor_lifetime(int minutes)
    {
        var options = Valid();
        options.TwoFactorTokenMinutes = minutes;

        var result = new JwtOptionsValidator().Validate(null, options);

        Assert.True(result.Failed);
    }

    [Fact]
    public void Ephemeral_postconfigure_fills_a_key_when_allowed_and_absent()
    {
        var options = Valid();
        options.SigningKey = null;
        options.AllowEphemeralDevelopmentKey = true;

        Configure(options);

        Assert.False(string.IsNullOrWhiteSpace(options.SigningKey));
        Assert.True(JwtSigningKey.TryDecode(options.SigningKey, out _, out _));
    }

    [Fact]
    public void Ephemeral_postconfigure_is_noop_when_not_allowed()
    {
        var options = Valid();
        options.SigningKey = null;
        options.AllowEphemeralDevelopmentKey = false;

        Configure(options);

        Assert.Null(options.SigningKey);
    }

    [Fact]
    public void Ephemeral_postconfigure_never_overwrites_a_configured_key()
    {
        var options = Valid();
        var configured = options.SigningKey;
        options.AllowEphemeralDevelopmentKey = true;

        Configure(options);

        Assert.Equal(configured, options.SigningKey);
    }

    private static void Configure(JwtOptions options) =>
        new JwtEphemeralKeyPostConfigure(NullLogger<JwtEphemeralKeyPostConfigure>.Instance)
            .PostConfigure(null, options);
}
