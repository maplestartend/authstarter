using AuthStarter.Application.Common.Interfaces;
using ErrorOr;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace AuthStarter.Infrastructure.Tokens;

/// <summary>
/// 以 <see cref="JsonWebTokenHandler"/> 簽發 HS256 存取權杖與登入第二階段用的 MFA 暫時權杖。claims 維持最小化
/// （<c>sub</c>、<c>jti</c>、<c>role</c>），並在標頭帶上 <c>kid</c>。無狀態且具執行緒安全，註冊為 Singleton。
/// access token 的驗章設定（釘 HS256、<c>ClockSkew = 0</c>）位於 API 的 JwtBearer 設定；MFA 暫時權杖用<strong>獨立
/// audience</strong>（<c>{Audience}.2fa</c>）並在本服務內自行驗章（故無法被 JwtBearer 當 access token 接受）。兩者讀同一份 <see cref="JwtOptions"/>。
/// </summary>
internal sealed class JwtTokenService : IJwtTokenService
{
    // MFA 暫時權杖的 purpose claim 值與 audience 後綴：用以把它與一般 access token 徹底區隔。
    private const string TwoFactorPurpose = "mfa_pending";
    private const string TwoFactorAudienceSuffix = ".2fa";

    private static readonly JsonWebTokenHandler Handler = new();

    private readonly JwtOptions _options;
    private readonly SigningCredentials _signingCredentials;
    private readonly TimeProvider _timeProvider;

    public JwtTokenService(IOptions<JwtOptions> options, TimeProvider timeProvider)
    {
        _options = options.Value;
        _timeProvider = timeProvider;

        // 在標頭標記 kid，使日後輪替金鑰／改用非對稱演算法時，驗章端能挑出正確的金鑰。
        var key = new SymmetricSecurityKey(JwtSigningKey.Decode(_options.SigningKey)) { KeyId = _options.KeyId };
        _signingCredentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);
    }

    private string TwoFactorAudience => _options.Audience + TwoFactorAudienceSuffix;

    public AccessToken CreateAccessToken(Guid userId, IEnumerable<string> roles)
    {
        var issuedAt = _timeProvider.GetUtcNow();
        var expiresAt = issuedAt.AddMinutes(_options.AccessTokenMinutes);

        var claims = new Dictionary<string, object>(StringComparer.Ordinal)
        {
            [JwtRegisteredClaimNames.Sub] = userId.ToString(),
            // 每枚權杖唯一的識別碼，方便稽核關聯，未來也可用於黑名單。
            [JwtRegisteredClaimNames.Jti] = Guid.NewGuid().ToString(),
        };

        var roleList = (roles ?? [])
            .Where(role => !string.IsNullOrWhiteSpace(role))
            .ToArray();
        if (roleList.Length > 0)
        {
            // 以陣列形式放入單一 "role" claim；驗章端設定 RoleClaimType = "role" 後，
            // 每個元素都會成為一個獨立的角色 claim，供 [Authorize(Roles = ...)] 使用。
            claims["role"] = roleList;
        }

        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = _options.Issuer,
            Audience = _options.Audience,
            IssuedAt = issuedAt.UtcDateTime,
            NotBefore = issuedAt.UtcDateTime,
            Expires = expiresAt.UtcDateTime,
            SigningCredentials = _signingCredentials,
            Claims = claims,
        };

        return new AccessToken(Handler.CreateToken(descriptor), expiresAt);
    }

    public TwoFactorToken CreateTwoFactorToken(Guid userId)
    {
        var issuedAt = _timeProvider.GetUtcNow();
        var expiresAt = issuedAt.AddMinutes(_options.TwoFactorTokenMinutes);

        var claims = new Dictionary<string, object>(StringComparer.Ordinal)
        {
            [JwtRegisteredClaimNames.Sub] = userId.ToString(),
            [JwtRegisteredClaimNames.Jti] = Guid.NewGuid().ToString(),
            // purpose 與獨立 audience 雙重標記：確保這枚權杖只能用於登入第二階段，無法當 access token。
            ["purpose"] = TwoFactorPurpose,
        };

        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = _options.Issuer,
            Audience = TwoFactorAudience,
            IssuedAt = issuedAt.UtcDateTime,
            NotBefore = issuedAt.UtcDateTime,
            Expires = expiresAt.UtcDateTime,
            SigningCredentials = _signingCredentials,
            Claims = claims,
        };

        return new TwoFactorToken(Handler.CreateToken(descriptor), expiresAt);
    }

    public async Task<ErrorOr<Guid>> ValidateTwoFactorTokenAsync(string token)
    {
        var parameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = _options.Issuer,
            ValidateAudience = true,
            ValidAudience = TwoFactorAudience, // 專屬 audience：與 access token 區隔
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = _signingCredentials.Key,
            ValidateLifetime = true,
            ClockSkew = TimeSpan.Zero,
            ValidAlgorithms = [SecurityAlgorithms.HmacSha256], // 釘 HS256，防 alg-confusion
        };

        var result = await Handler.ValidateTokenAsync(token, parameters);
        if (!result.IsValid)
        {
            return InvalidTwoFactorToken;
        }

        // 額外確認 purpose claim，避免任何同 issuer/audience 但用途不符的權杖被接受。
        if (!result.Claims.TryGetValue("purpose", out var purpose)
            || purpose is not string purposeValue
            || !string.Equals(purposeValue, TwoFactorPurpose, StringComparison.Ordinal))
        {
            return InvalidTwoFactorToken;
        }

        if (!result.Claims.TryGetValue(JwtRegisteredClaimNames.Sub, out var sub)
            || sub is not string subValue
            || !Guid.TryParse(subValue, out var userId))
        {
            return InvalidTwoFactorToken;
        }

        return userId;
    }

    // MFA 暫時權杖無效／過期／用途不符時的通用錯誤（不洩漏失敗原因）。
    private static readonly Error InvalidTwoFactorToken =
        Error.Unauthorized("two_factor.invalid_token", "The two-factor session is invalid or has expired.");
}
