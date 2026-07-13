using AuthStarter.Application.Common.Interfaces;
using AuthStarter.Infrastructure.Persistence;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace AuthStarter.Infrastructure.Identity;

/// <summary>
/// 把 ASP.NET Core Identity 純粹當作「使用者／憑證儲存層」接上：以 EF Core stores（<see cref="AppDbContext"/>）
/// 提供帳號、lockout、信箱確認、2FA 與 passkey 的底層資料表。登入流程改用 <see cref="UserManager{TUser}"/>
/// 搭配自訂的 Argon2id <see cref="IPasswordHasher{TUser}"/> 與自簽 JWT；<em>不</em>用 Identity 的 cookie 登入。
///
/// M8a 起接上 token providers + Data Protection（信箱確認／密碼重設／2FA）。
/// <strong>M8c</strong> 起接上 <see cref="SignInManager{TUser}"/>（passkey attestation/assertion 需要）與
/// schema v3（passkey 資料表）；登入仍只用低階 attestation/assertion 驗證、再自簽 JWT，不種登入 cookie。
/// 對應的 Identity cookie scheme（供 passkey challenge 暫存）註冊於 API 組合根（<c>AddJwtAuthentication</c>），
/// 預設 scheme 維持 JWT bearer。
/// </summary>
internal static class IdentityServiceCollectionExtensions
{
    public static IServiceCollection AddIdentityStore(this IServiceCollection services, IConfiguration configuration)
    {
        // Data Protection：信箱確認／密碼重設的預設 token provider、以及 passkey challenge cookie 皆以它保護。
        // 正式環境多副本須共用／持久化 key ring，否則重啟會使未使用的 token／進行中的 passkey 流程失效。
        // 選配旗標 DataProtection:PersistKeysToDatabase（預設 false＝行為不變）：true 時把 key ring 持久化到
        // PostgreSQL 的 DataProtectionKeys 表——適合免費層 PaaS 這類頻繁重啟／多副本、又沒有持久 volume 的部署。
        var dataProtection = services.AddDataProtection();
        if (configuration.GetValue("DataProtection:PersistKeysToDatabase", false))
        {
            dataProtection.PersistKeysToDbContext<AppDbContext>();
        }

        // SignInManager 需要 IHttpContextAccessor（passkey 的 challenge 狀態存在 HttpContext 的 cookie）。
        services.AddHttpContextAccessor();

        services.AddIdentityCore<AppUser>(options =>
            {
                // 一信箱一帳號（DB 唯一性由 NormalizedEmail 唯一索引保證；citext 使其不分大小寫）。
                options.User.RequireUniqueEmail = true;

                // 預設啟用 lockout，緩解線上暴力破解。
                options.Lockout.MaxFailedAccessAttempts = 5;
                options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
                options.Lockout.AllowedForNewUsers = true;

                // Identity 的密碼複雜度驗證器仍會在建立帳號時對明文密碼把關（雜湊則由 Argon2id 負責）。
                options.Password.RequiredLength = 12;
                options.Password.RequireNonAlphanumeric = false;

                // M8a：開啟信箱確認（未確認不得登入，由 ValidateCredentialsAsync 顯式檢查、回通用錯誤防列舉）。
                options.SignIn.RequireConfirmedEmail = true;

                // 密碼重設改用短命的專用 provider。
                options.Tokens.PasswordResetTokenProvider = PasswordResetTokenProvider<AppUser>.ProviderName;

                // M8c：啟用 schema v3（含 AspNetUserPasskeys 表），使 store 端 passkey CRUD 與模型生效。schema 版本由
                // ApplicationServiceProvider 上的這份 IdentityOptions 決定（基底 OnModelCreating 讀 GetStoreOptions()）：
                // runtime 即此處設定；design-time（migration）由 DesignTimeDbContextFactory 以 UseApplicationServiceProvider 提供同版本。
                options.Stores.SchemaVersion = IdentitySchemaVersions.Version3;
            })
            .AddRoles<AppRole>()
            .AddEntityFrameworkStores<AppDbContext>()
            .AddDefaultTokenProviders()
            .AddTokenProvider<PasswordResetTokenProvider<AppUser>>(PasswordResetTokenProvider<AppUser>.ProviderName)
            .AddSignInManager(); // M8c：passkey attestation/assertion 在 SignInManager 上

        // token 壽命：信箱確認預設 1 天；密碼重設刻意短命 1 小時。
        services.Configure<DataProtectionTokenProviderOptions>(options => options.TokenLifespan = TimeSpan.FromDays(1));
        services.Configure<PasswordResetTokenProviderOptions>(options => options.TokenLifespan = TimeSpan.FromHours(1));

        // Passkey RP（Relying Party）設定：ServerDomain（RP ID）。留空＝由 host header 推導（dev 便利；正式建議明設網域，
        // 並確保 host header 受信任——見 README）。其餘採框架預設（UserVerification 等）。
        services.Configure<IdentityPasskeyOptions>(options =>
        {
            var serverDomain = configuration["Passkey:ServerDomain"];
            if (!string.IsNullOrWhiteSpace(serverDomain))
            {
                options.ServerDomain = serverDomain;
            }
        });

        // 注意：AddIdentityCore 以 TryAdd 註冊預設的 IPasswordHasher<AppUser>，故保留 AddCrypto 先註冊的 Argon2id 版本。

        // 選配的 demo seed 帳號（公開 demo 用；預設停用）。啟用卻缺 Email/Password 即於啟動快速失敗；
        // 實際的建立在啟動流程呼叫 SeedDemoUserAsync（見 DemoSeedUserExtensions）。
        services.AddOptions<DemoSeedUserOptions>()
            .Bind(configuration.GetSection(DemoSeedUserOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IValidateOptions<DemoSeedUserOptions>, DemoSeedUserOptionsValidator>());

        // Application ports（皆 Scoped，相依 scoped 的 UserManager/SignInManager）。
        services.AddScoped<IIdentityService, IdentityService>();
        services.AddScoped<ITwoFactorService, TwoFactorService>();
        services.AddScoped<IPasskeyService, PasskeyService>();
        services.AddScoped<IExternalAuthService, ExternalAuthService>(); // M8d：外部登入（Google OIDC）
        services.AddScoped<IUserProfileService, UserProfileService>();   // M9b：個人資料 PII + 管理員清單

        return services;
    }
}
