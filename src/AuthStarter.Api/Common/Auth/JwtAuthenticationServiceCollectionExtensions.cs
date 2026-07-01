using AuthStarter.Infrastructure.Tokens;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace AuthStarter.Api.Common.Auth;

/// <summary>
/// 設定 JWT bearer 驗章——這一端需要 ASP.NET Core 共享框架，因此放在 API 組合根，而非 Infrastructure。
/// 驗章參數刻意嚴格：驗 issuer／audience／lifetime／簽章金鑰、<c>ClockSkew = 0</c>（不容忍過期），並
/// <strong>釘定 HS256</strong>（封死 alg-confusion 與 <c>alg:none</c> 攻擊）。金鑰與 issuer／audience
/// 都讀取與簽發端相同的 <see cref="JwtOptions"/>，確保兩端一致（含開發環境的暫時性金鑰）。
///
/// <para>
/// 另註冊 Identity cookie schemes（<c>AddIdentityCookies</c>）——<strong>僅</strong>為了讓 M8c passkey 流程能把
/// WebAuthn challenge 暫存於 <c>IdentityConstants.TwoFactorUserIdScheme</c> cookie。<strong>預設 scheme 仍是 JWT bearer</strong>
/// （由 <c>AddAuthentication(JwtBearerDefaults.AuthenticationScheme)</c> 設定），passkey 方法以明確 scheme 讀寫該 cookie，
/// 故 <c>[Authorize]</c> 仍走 bearer、不受 cookie 影響；我們也<em>不</em>用 Identity 的 cookie 登入。
/// </para>
/// </summary>
public static class JwtAuthenticationServiceCollectionExtensions
{
    public static IServiceCollection AddJwtAuthentication(this IServiceCollection services)
    {
        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer()
            .AddIdentityCookies();

        // 透過 DI 解析 JwtOptions（已套用 PostConfigure 並通過驗證）來組裝驗章參數，
        // 確保用到的金鑰與簽發端是同一把（開發環境的暫時性金鑰也一致）。
        services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
            .Configure<IOptions<JwtOptions>>((bearer, jwtOptions) =>
            {
                var jwt = jwtOptions.Value;
                var key = new SymmetricSecurityKey(JwtSigningKey.Decode(jwt.SigningKey)) { KeyId = jwt.KeyId };

                // 保留 JWT 原始 claim 型別（sub 維持為 sub），不套用舊式的 claim 對應。
                bearer.MapInboundClaims = false;
                bearer.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidIssuer = jwt.Issuer,
                    ValidateAudience = true,
                    ValidAudience = jwt.Audience,
                    ValidateIssuerSigningKey = true,
                    IssuerSigningKey = key,
                    ValidateLifetime = true,
                    ClockSkew = TimeSpan.Zero,
                    // 釘定演算法：拒收任何非 HS256 的權杖（防 alg-confusion / alg:none）。
                    ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
                    NameClaimType = JwtRegisteredClaimNames.Sub,
                    RoleClaimType = "role",
                };
            });

        services.AddAuthorization();

        return services;
    }
}
