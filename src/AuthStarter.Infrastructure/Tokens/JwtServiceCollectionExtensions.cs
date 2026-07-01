using AuthStarter.Application.Common.Interfaces;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace AuthStarter.Infrastructure.Tokens;

/// <summary>
/// 註冊 JWT 簽發：繫結並驗證 <see cref="JwtOptions"/>（含開發環境的暫時性金鑰後備機制與
/// 啟動時快速失敗），以及無狀態的 <see cref="IJwtTokenService"/> Singleton。對應的「驗章」
/// （JwtBearer scheme）需要 ASP.NET Core 共享框架，因此註冊於 API 組合根（見 <c>AddJwtAuthentication</c>），
/// 但兩端讀取的是同一份 <see cref="JwtOptions"/>。
/// </summary>
internal static class JwtServiceCollectionExtensions
{
    public static IServiceCollection AddJwt(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<JwtOptions>()
            .Bind(configuration.GetSection(JwtOptions.SectionName))
            .ValidateOnStart();

        // 開發環境補金鑰（PostConfigure）→ 啟動時驗證（IValidateOptions）。兩者皆在 .Value 第一次被取用前執行。
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IPostConfigureOptions<JwtOptions>, JwtEphemeralKeyPostConfigure>());
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IValidateOptions<JwtOptions>, JwtOptionsValidator>());

        services.AddSingleton<IJwtTokenService, JwtTokenService>();

        return services;
    }
}
