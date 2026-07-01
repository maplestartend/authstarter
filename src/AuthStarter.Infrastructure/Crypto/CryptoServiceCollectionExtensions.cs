using AuthStarter.Application.Common.Interfaces;
using AuthStarter.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace AuthStarter.Infrastructure.Crypto;

/// <summary>
/// 註冊各項 crypto 轉接器：Argon2id 密碼雜湊、建構在 envelope 金鑰環之上的 AES-256-GCM
/// 欄位加密，以及 HMAC blind index。這些全都是無狀態、執行緒安全的 Singleton。
/// </summary>
internal static class CryptoServiceCollectionExtensions
{
    public static IServiceCollection AddCrypto(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<CryptoOptions>(configuration.GetSection(CryptoOptions.SectionName));

        services.AddSingleton<IKeyProvider, EnvelopeKeyProvider>();
        services.AddSingleton<IFieldEncryptor, AesGcmFieldEncryptor>();
        services.AddSingleton<IBlindIndex, HmacBlindIndex>();

        // 在 Identity 的 AddIdentityCore<AppUser>()（M5）之前註冊，這樣其 TryAdd 便會保留我們這一個。
        services.AddSingleton<IPasswordHasher<AppUser>, Argon2PasswordHasher>();

        // 在啟動時就解析這些 crypto Singleton，讓設定錯誤的部署能在此處盡早失敗，
        // 而不是在第一個觸及加密的請求上才出錯。
        services.AddHostedService<CryptoStartupValidator>();

        return services;
    }
}
