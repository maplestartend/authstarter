using System.Security.Claims;
using System.Security.Cryptography;
using AuthStarter.Infrastructure.Tokens;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace AuthStarter.Infrastructure.UnitTests.Tokens;

public sealed class JwtTokenServiceTests
{
    private const string Issuer = "https://issuer.test";
    private const string Audience = "audience.test";
    private const string KeyId = "test-kid";

    // 64 位元組：足以讓測試也能用 HS384/HS512 簽發（IdentityModel 對這些演算法有更高的金鑰長度下限），
    // 以便在「相同金鑰、只換演算法」的前提下精準地測試演算法釘定的拒絕行為。HS256 對 >= 32 位元組金鑰一樣適用。
    private static readonly string SigningKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(64));

    // 以固定時鐘鑄造權杖，讓 iat/nbf/exp 可被精準斷言。
    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private static JwtTokenService Create(
        DateTimeOffset now, int accessMinutes = 15, string signingKey = null!)
    {
        var options = new JwtOptions
        {
            Issuer = Issuer,
            Audience = Audience,
            KeyId = KeyId,
            SigningKey = signingKey ?? SigningKey,
            AccessTokenMinutes = accessMinutes,
        };
        return new JwtTokenService(Options.Create(options), new FixedTimeProvider(now));
    }

    // 鏡像 API 端 JwtBearer 的驗章參數（釘 HS256、ClockSkew=0），讓單元測試也走真實的驗章規則。
    // 真實 HTTP 管線的端到端驗證留待 M11 的整合測試。
    private static TokenValidationParameters ValidationParameters(string signingKey = null!) => new()
    {
        ValidateIssuer = true,
        ValidIssuer = Issuer,
        ValidateAudience = true,
        ValidAudience = Audience,
        ValidateIssuerSigningKey = true,
        IssuerSigningKey = new SymmetricSecurityKey(Convert.FromBase64String(signingKey ?? SigningKey)) { KeyId = KeyId },
        ValidateLifetime = true,
        ClockSkew = TimeSpan.Zero,
        ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
        NameClaimType = JwtRegisteredClaimNames.Sub,
        RoleClaimType = "role",
    };

    [Fact]
    public async Task Issued_token_validates_and_carries_the_subject()
    {
        var userId = Guid.CreateVersion7();
        var service = Create(DateTimeOffset.UtcNow);

        var token = service.CreateAccessToken(userId, []);

        var result = await new JsonWebTokenHandler().ValidateTokenAsync(token.Value, ValidationParameters());

        Assert.True(result.IsValid);
        var sub = result.ClaimsIdentity.FindFirst(JwtRegisteredClaimNames.Sub)?.Value;
        Assert.Equal(userId.ToString(), sub);
    }

    [Fact]
    public void Header_carries_kid_and_pins_HS256()
    {
        var service = Create(DateTimeOffset.UtcNow);

        var token = service.CreateAccessToken(Guid.CreateVersion7(), []);

        var jwt = new JsonWebToken(token.Value);
        Assert.Equal(KeyId, jwt.Kid);
        Assert.Equal(SecurityAlgorithms.HmacSha256, jwt.Alg);
    }

    [Fact]
    public void Expiry_is_issued_at_plus_configured_lifetime()
    {
        var now = new DateTimeOffset(2026, 6, 29, 12, 0, 0, TimeSpan.Zero);
        var service = Create(now, accessMinutes: 15);

        var token = service.CreateAccessToken(Guid.CreateVersion7(), []);

        // 容忍 JWT 以秒為單位截斷的微小差異。
        Assert.True((token.ExpiresAt - now.AddMinutes(15)).Duration() < TimeSpan.FromSeconds(1));
    }

    [Fact]
    public void Each_token_gets_a_unique_jti()
    {
        var service = Create(DateTimeOffset.UtcNow);
        var userId = Guid.CreateVersion7();

        var jti1 = new JsonWebToken(service.CreateAccessToken(userId, []).Value).Id;
        var jti2 = new JsonWebToken(service.CreateAccessToken(userId, []).Value).Id;

        Assert.False(string.IsNullOrEmpty(jti1));
        Assert.NotEqual(jti1, jti2);
    }

    [Fact]
    public async Task Roles_are_emitted_as_role_claims()
    {
        var service = Create(DateTimeOffset.UtcNow);

        var token = service.CreateAccessToken(Guid.CreateVersion7(), ["Admin", "User"]);

        var result = await new JsonWebTokenHandler().ValidateTokenAsync(token.Value, ValidationParameters());
        var principal = new ClaimsPrincipal(result.ClaimsIdentity);

        Assert.True(result.IsValid);
        Assert.True(principal.IsInRole("Admin"));
        Assert.True(principal.IsInRole("User"));
    }

    [Fact]
    public void No_roles_emits_no_role_claim()
    {
        var service = Create(DateTimeOffset.UtcNow);

        var token = service.CreateAccessToken(Guid.CreateVersion7(), []);

        var jwt = new JsonWebToken(token.Value);
        Assert.DoesNotContain(jwt.Claims, claim => claim.Type == "role");
    }

    [Fact]
    public void Blank_role_entries_are_dropped()
    {
        var service = Create(DateTimeOffset.UtcNow);

        var token = service.CreateAccessToken(Guid.CreateVersion7(), ["Admin", "  ", ""]);

        var jwt = new JsonWebToken(token.Value);
        Assert.Single(jwt.Claims, claim => claim.Type == "role");
    }

    [Fact]
    public async Task Expired_token_is_rejected_when_clock_skew_is_zero()
    {
        // 以遠在過去的固定時鐘簽發，使權杖相對於目前真實時間早已過期。
        var service = Create(new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero), accessMinutes: 1);

        var token = service.CreateAccessToken(Guid.CreateVersion7(), []);

        var result = await new JsonWebTokenHandler().ValidateTokenAsync(token.Value, ValidationParameters());
        Assert.False(result.IsValid);
        Assert.IsType<SecurityTokenExpiredException>(result.Exception);
    }

    [Fact]
    public async Task Tampered_payload_is_rejected()
    {
        var service = Create(DateTimeOffset.UtcNow);
        var token = service.CreateAccessToken(Guid.CreateVersion7(), []);

        var parts = token.Value.Split('.');
        // 竄改 payload 區段的最後一個字元，破壞簽章。
        var lastChar = parts[1][^1] == 'A' ? 'B' : 'A';
        parts[1] = string.Concat(parts[1].AsSpan(0, parts[1].Length - 1), lastChar.ToString());
        var tampered = string.Join('.', parts);

        var result = await new JsonWebTokenHandler().ValidateTokenAsync(tampered, ValidationParameters());
        Assert.False(result.IsValid);
    }

    [Fact]
    public async Task Token_signed_with_a_different_key_is_rejected()
    {
        var service = Create(DateTimeOffset.UtcNow);
        var token = service.CreateAccessToken(Guid.CreateVersion7(), []);

        var otherKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        var result = await new JsonWebTokenHandler().ValidateTokenAsync(token.Value, ValidationParameters(otherKey));
        Assert.False(result.IsValid);
    }

    [Fact]
    public async Task Wrong_issuer_is_rejected()
    {
        var service = Create(DateTimeOffset.UtcNow);
        var token = service.CreateAccessToken(Guid.CreateVersion7(), []);

        var parameters = ValidationParameters();
        parameters.ValidIssuer = "https://attacker.test";

        var result = await new JsonWebTokenHandler().ValidateTokenAsync(token.Value, parameters);
        Assert.False(result.IsValid);
    }

    [Fact]
    public async Task Wrong_audience_is_rejected()
    {
        var service = Create(DateTimeOffset.UtcNow);
        var token = service.CreateAccessToken(Guid.CreateVersion7(), []);

        var parameters = ValidationParameters();
        parameters.ValidAudience = "some.other.api";

        var result = await new JsonWebTokenHandler().ValidateTokenAsync(token.Value, parameters);
        Assert.False(result.IsValid);
    }

    [Fact]
    public async Task Token_signed_with_a_non_pinned_algorithm_is_rejected()
    {
        // 用「相同的」對稱金鑰位元組、但改以 HS384（未列入 ValidAlgorithms）簽發一枚權杖。
        // 這正是 alg-confusion 的核心：若不釘定演算法，IdentityModel 預設會接受該金鑰支援的任何演算法。
        var keyBytes = Convert.FromBase64String(SigningKey);
        var credentials = new SigningCredentials(
            new SymmetricSecurityKey(keyBytes) { KeyId = KeyId }, SecurityAlgorithms.HmacSha384);
        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = Issuer,
            Audience = Audience,
            Expires = DateTimeOffset.UtcNow.AddMinutes(15).UtcDateTime,
            SigningCredentials = credentials,
            Claims = new Dictionary<string, object>(StringComparer.Ordinal)
            {
                [JwtRegisteredClaimNames.Sub] = Guid.CreateVersion7().ToString(),
            },
        };
        var forged = new JsonWebTokenHandler().CreateToken(descriptor);

        // 在釘定 HS256 的參數下：即使簽章金鑰正確，非 HS256 的演算法仍被拒絕（封死 alg-confusion / alg:none）。
        var rejected = await new JsonWebTokenHandler().ValidateTokenAsync(forged, ValidationParameters());
        Assert.False(rejected.IsValid);

        // 對照組：把 HS384 也納入 ValidAlgorithms 後，同一枚權杖即驗證通過——證明「拒絕」純粹來自演算法釘定，
        // 而非金鑰／簽章本身有問題（精準隔離 alg-pinning 為拒絕原因，且不依賴脆弱的例外型別斷言）。
        var widened = ValidationParameters();
        widened.ValidAlgorithms = [SecurityAlgorithms.HmacSha256, SecurityAlgorithms.HmacSha384];
        var accepted = await new JsonWebTokenHandler().ValidateTokenAsync(forged, widened);
        Assert.True(accepted.IsValid);
    }
}
