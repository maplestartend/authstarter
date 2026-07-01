using System.Security.Cryptography;
using AuthStarter.Infrastructure.Tokens;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace AuthStarter.Infrastructure.UnitTests.Tokens;

/// <summary>
/// MFA 暫時權杖（登入第二階段）的測試：建立→驗證 round-trip 取回 userId、竄改／過期被拒，
/// 以及<strong>關鍵的權杖區隔</strong>——MFA 權杖<em>不能</em>被一般 access token 驗章參數接受（防 2FA 繞過），
/// access token 也<em>不能</em>被 MFA 驗證接受。
/// </summary>
public sealed class JwtTwoFactorTokenTests
{
    private const string Issuer = "https://issuer.test";
    private const string Audience = "audience.test";
    private const string KeyId = "test-kid";

    private static readonly string SigningKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(64));

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private static JwtTokenService Create(DateTimeOffset now, int twoFactorMinutes = 5)
    {
        var options = new JwtOptions
        {
            Issuer = Issuer,
            Audience = Audience,
            KeyId = KeyId,
            SigningKey = SigningKey,
            TwoFactorTokenMinutes = twoFactorMinutes,
        };
        return new JwtTokenService(Options.Create(options), new FixedTimeProvider(now));
    }

    // 一般 access token 的驗章參數（audience = "audience.test"，無 purpose 限制）。
    private static TokenValidationParameters AccessValidationParameters() => new()
    {
        ValidateIssuer = true,
        ValidIssuer = Issuer,
        ValidateAudience = true,
        ValidAudience = Audience,
        ValidateIssuerSigningKey = true,
        IssuerSigningKey = new SymmetricSecurityKey(Convert.FromBase64String(SigningKey)) { KeyId = KeyId },
        ValidateLifetime = true,
        ClockSkew = TimeSpan.Zero,
        ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
    };

    [Fact]
    public async Task TwoFactorToken_roundtrips_and_carries_the_subject()
    {
        var userId = Guid.CreateVersion7();
        var service = Create(DateTimeOffset.UtcNow);

        var token = service.CreateTwoFactorToken(userId);
        var result = await service.ValidateTwoFactorTokenAsync(token.Value);

        Assert.False(result.IsError);
        Assert.Equal(userId, result.Value);
    }

    [Fact]
    public async Task Tampered_two_factor_token_is_rejected()
    {
        var service = Create(DateTimeOffset.UtcNow);
        var token = service.CreateTwoFactorToken(Guid.CreateVersion7());

        var parts = token.Value.Split('.');
        var lastChar = parts[1][^1] == 'A' ? 'B' : 'A';
        parts[1] = string.Concat(parts[1].AsSpan(0, parts[1].Length - 1), lastChar.ToString());
        var tampered = string.Join('.', parts);

        var result = await service.ValidateTwoFactorTokenAsync(tampered);

        Assert.True(result.IsError);
        Assert.Equal("two_factor.invalid_token", result.FirstError.Code);
    }

    [Fact]
    public async Task Expired_two_factor_token_is_rejected()
    {
        // 以遠在過去的固定時鐘簽發，使權杖相對於現在早已過期。
        var service = Create(new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero), twoFactorMinutes: 5);
        var token = service.CreateTwoFactorToken(Guid.CreateVersion7());

        var result = await service.ValidateTwoFactorTokenAsync(token.Value);

        Assert.True(result.IsError);
    }

    [Fact]
    public async Task Access_token_is_not_accepted_as_a_two_factor_token()
    {
        // access token 的 audience 是 "audience.test"，而 MFA 驗證要求 "audience.test.2fa" → 必須被拒。
        var service = Create(DateTimeOffset.UtcNow);
        var accessToken = service.CreateAccessToken(Guid.CreateVersion7(), []);

        var result = await service.ValidateTwoFactorTokenAsync(accessToken.Value);

        Assert.True(result.IsError);
        Assert.Equal("two_factor.invalid_token", result.FirstError.Code);
    }

    [Fact]
    public async Task Two_factor_token_cannot_be_used_as_an_access_token()
    {
        // 關鍵的 2FA 繞過防線：MFA 暫時權杖（audience "audience.test.2fa"）必須被一般 access token 驗章拒絕，
        // 否則只憑第一階段的 MFA 權杖就能存取受保護資源、跳過第二因素。
        var service = Create(DateTimeOffset.UtcNow);
        var mfaToken = service.CreateTwoFactorToken(Guid.CreateVersion7());

        var result = await new JsonWebTokenHandler().ValidateTokenAsync(mfaToken.Value, AccessValidationParameters());

        Assert.False(result.IsValid);
    }
}
