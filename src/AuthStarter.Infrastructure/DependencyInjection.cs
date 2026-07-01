using AuthStarter.Application.Common.Interfaces;
using AuthStarter.Domain.Enums;
using AuthStarter.Infrastructure.Crypto;
using AuthStarter.Infrastructure.Email;
using AuthStarter.Infrastructure.Identity;
using AuthStarter.Infrastructure.Persistence;
using AuthStarter.Infrastructure.Persistence.Interceptors;
using AuthStarter.Infrastructure.Tokens;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace AuthStarter.Infrastructure;

/// <summary>
/// 註冊 Infrastructure 層：池化的 Npgsql data source、EF Core context（僅透過
/// <see cref="IAppDbContext"/> 對外公開給 Application 層）、稽核 interceptor、加密轉接器
/// （Argon2id 雜湊、AES-256-GCM 欄位加密、HMAC blind index），以及資料庫就緒 health
/// check（標記為 <c>ready</c>，因此支撐 <c>/health/ready</c> 端點）。
/// </summary>
public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("Postgres")
            ?? throw new InvalidOperationException("Connection string 'Postgres' is not configured.");

        // 為整個應用程式提供單一池化的 data source，承載 dynamic-JSON 與原生 enum 對應。
        var dataSource = AppDataSource.Build(connectionString);
        services.AddSingleton(dataSource);

        // 預設使用系統時鐘；測試會以 FakeTimeProvider 替換，以取得具確定性的時間戳記。
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<AuditSaveChangesInterceptor>();

        services.AddDbContext<AppDbContext>((serviceProvider, options) =>
            options
                .UseNpgsql(
                    serviceProvider.GetRequiredService<NpgsqlDataSource>(),
                    npgsql => npgsql
                        .MigrationsAssembly(typeof(AppDbContext).Assembly.FullName)
                        .MapEnum<NoteCategory>(AppDataSource.NoteCategoryPgType))
                .AddInterceptors(serviceProvider.GetRequiredService<AuditSaveChangesInterceptor>()));

        services.AddScoped<IAppDbContext>(serviceProvider => serviceProvider.GetRequiredService<AppDbContext>());

        // 加密轉接器：Argon2id 雜湊、AES-256-GCM 欄位加密、HMAC blind index。
        // 必須在 AddIdentityStore 之前，這樣 Identity 對 IPasswordHasher<AppUser> 的 TryAdd 會保留我們的 Argon2id 版本。
        services.AddCrypto(configuration);

        // Identity 作為使用者／憑證儲存層（EF stores）、SignInManager（passkey）、token providers，以及自簽 JWT 簽發。
        services.AddIdentityStore(configuration);
        services.AddJwt(configuration);

        // Refresh token 生命週期（輪替 + family 重用偵測）與過期清理背景服務。
        services.AddRefreshTokens(configuration);

        // 帳號通知信（信箱確認／密碼重設）：連結組裝 + 傳輸器（dev log / prod SMTP）。
        services.AddEmail(configuration);

        services.AddHealthChecks()
            .AddNpgSql(connectionString, name: "postgres", tags: ["ready"]);

        return services;
    }
}
