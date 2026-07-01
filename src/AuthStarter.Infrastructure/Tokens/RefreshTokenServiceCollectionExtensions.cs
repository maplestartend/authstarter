using AuthStarter.Application.Common.Interfaces;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace AuthStarter.Infrastructure.Tokens;

/// <summary>
/// 註冊 refresh token 的生命週期服務（<see cref="IRefreshTokenService"/>，因相依 scoped 的
/// <c>IAppDbContext</c> 而為 Scoped），以及過期清理背景服務及其設定。
/// </summary>
internal static class RefreshTokenServiceCollectionExtensions
{
    public static IServiceCollection AddRefreshTokens(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddScoped<IRefreshTokenService, RefreshTokenService>();

        services.AddOptions<RefreshTokenCleanupOptions>()
            .Bind(configuration.GetSection(RefreshTokenCleanupOptions.SectionName))
            .ValidateOnStart();
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IValidateOptions<RefreshTokenCleanupOptions>, RefreshTokenCleanupOptionsValidator>());

        services.AddHostedService<ExpiredRefreshTokenCleanupService>();

        return services;
    }
}
