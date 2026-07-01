using AuthStarter.Application.Common.Interfaces;
using AuthStarter.Infrastructure.Crypto;
using AuthStarter.Infrastructure.Identity;
using AuthStarter.Infrastructure.Persistence;
using AuthStarter.Infrastructure.Persistence.Interceptors;
using ErrorOr;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace AuthStarter.Infrastructure.IntegrationTests;

/// <summary>
/// ExternalAuthService 的 <see cref="IExternalAuthService.FindOrCreateAsync"/> 對真實 PostgreSQL + Identity stack 的
/// 整合測試（外部登入＝Google OIDC 的 find-or-create + 連結）。聚焦安全核心：<strong>僅已驗證信箱</strong>才連結／建帳、
/// 新帳號建立即標記信箱已確認、以信箱連結既有帳號、回訪以 (provider, key) 收斂到同一使用者，以及並發相同外部登入
/// 恰好建立一個使用者。
/// <para>
/// 讀外部 cookie 的 <c>ReadExternalLoginAsync</c> 相依真實 HTTP pipeline（OAuth 回呼 + external cookie），於
/// Api.IntegrationTests 以端點層級驗證；此處以可純 DI 測試的 <c>FindOrCreateAsync</c> 為主（同 PasskeyServiceStoreTests 取捨）。
/// </para>
/// </summary>
public sealed class ExternalAuthServiceTests(PostgresFixture fixture) : IAsyncLifetime
{
    private const string ProviderName = "Google";
    private const string LocalPassword = "Correct-Horse-Battery-9";

    private static readonly PasswordHashingOptions FastHashing = new()
    {
        MemorySizeKib = 8,
        Iterations = 1,
        DegreeOfParallelism = 1,
        SaltSizeBytes = 16,
        HashSizeBytes = 32,
    };

    private ServiceProvider? _provider;
    private ServiceProvider Provider => _provider ??= BuildProvider();

    private static string UniqueEmail() => $"ext-{Guid.NewGuid():N}@example.com";
    private static string UniqueKey() => $"google-{Guid.NewGuid():N}";

    private ServiceProvider BuildProvider()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(TimeProvider.System);

        services.AddDbContext<AppDbContext>(options => options
            .UseNpgsql(fixture.DataSource, npgsql => npgsql.MigrationsAssembly(typeof(AppDbContext).Assembly.FullName))
            .AddInterceptors(new AuditSaveChangesInterceptor(TimeProvider.System)));
        services.AddScoped<IAppDbContext>(serviceProvider => serviceProvider.GetRequiredService<AppDbContext>());

        services.Configure<CryptoOptions>(options => options.PasswordHashing = FastHashing);
        services.AddSingleton<IPasswordHasher<AppUser>, Argon2PasswordHasher>();

        services.AddIdentityStore(new ConfigurationBuilder().Build());

        // ExternalAuthService 相依 SignInManager（其建構需要 auth scheme provider）。FindOrCreateAsync 雖只用
        // UserManager，但 SignInManager 仍須可被建構——加上核心 auth 服務即可（正式環境由 Api 的 AddJwtAuthentication 提供）。
        services.AddAuthentication();

        return services.BuildServiceProvider();
    }

    // ── 每個操作一個 scope（模擬 per-request）──────────────────────────────────
    private async Task<ErrorOr<AuthenticatedUser>> FindOrCreate(string key, string? email, bool verified)
    {
        await using var scope = Provider.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IExternalAuthService>()
            .FindOrCreateAsync(
                new ExternalLoginDescriptor(ProviderName, key, email, verified, "Test User"),
                TestContext.Current.CancellationToken);
    }

    private async Task<Guid> RegisterLocalAsync(string email)
    {
        await using var scope = Provider.CreateAsyncScope();
        var result = await scope.ServiceProvider.GetRequiredService<IIdentityService>()
            .RegisterAsync(email, LocalPassword, TestContext.Current.CancellationToken);
        Assert.False(result.IsError);
        return result.Value;
    }

    private async Task<bool> HasLogin(string key)
    {
        await using var scope = Provider.CreateAsyncScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        return await userManager.FindByLoginAsync(ProviderName, key) is not null;
    }

    private async Task<bool> IsEmailConfirmed(Guid userId)
    {
        await using var scope = Provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var user = await db.Users.AsNoTracking()
            .FirstAsync(u => u.Id == userId, TestContext.Current.CancellationToken);
        return user.EmailConfirmed;
    }

    private async Task<int> CountUsersByEmail(string email)
    {
        await using var scope = Provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var normalized = email.ToUpperInvariant();
        return await db.Users.AsNoTracking()
            .CountAsync(u => u.NormalizedEmail == normalized, TestContext.Current.CancellationToken);
    }

    // ── 測試 ───────────────────────────────────────────────────────────────
    [Fact]
    public async Task FindOrCreate_NewVerifiedUser_CreatesConfirmedAccount_AndLinksLogin()
    {
        var email = UniqueEmail();
        var key = UniqueKey();

        var result = await FindOrCreate(key, email, verified: true);

        Assert.False(result.IsError);
        Assert.NotEqual(Guid.Empty, result.Value.UserId);
        Assert.Empty(result.Value.Roles); // 新外部帳號預設無角色
        Assert.True(await HasLogin(key)); // AspNetUserLogins 已寫入 (Google, key)
        Assert.True(await IsEmailConfirmed(result.Value.UserId)); // 外部 IdP 已驗證信箱 → 標記已確認
    }

    [Fact]
    public async Task FindOrCreate_UnverifiedEmail_ReturnsError_AndCreatesNoUser()
    {
        var email = UniqueEmail();
        var key = UniqueKey();

        var result = await FindOrCreate(key, email, verified: false);

        Assert.True(result.IsError);
        Assert.Equal(ErrorType.Unauthorized, result.FirstError.Type);
        Assert.Equal("external_login.email_not_verified", result.FirstError.Code);
        Assert.Equal(0, await CountUsersByEmail(email)); // 未建立任何帳號
        Assert.False(await HasLogin(key));
    }

    [Fact]
    public async Task FindOrCreate_MissingEmail_ReturnsError()
    {
        var result = await FindOrCreate(UniqueKey(), email: null, verified: true);

        Assert.True(result.IsError);
        Assert.Equal("external_login.email_not_verified", result.FirstError.Code);
    }

    [Fact]
    public async Task FindOrCreate_SameProviderKeyTwice_ReturnsSameUser_NoDuplicate()
    {
        var email = UniqueEmail();
        var key = UniqueKey();

        var first = await FindOrCreate(key, email, verified: true);
        var second = await FindOrCreate(key, email, verified: true);

        Assert.False(first.IsError);
        Assert.False(second.IsError);
        Assert.Equal(first.Value.UserId, second.Value.UserId); // 回訪以 (provider, key) 收斂到同一使用者
        Assert.Equal(1, await CountUsersByEmail(email));
    }

    [Fact]
    public async Task FindOrCreate_ExistingLocalAccountByEmail_LinksLogin_AndConfirmsEmail()
    {
        // 既有本地（密碼）帳號，信箱尚未確認；以相同已驗證信箱的 Google 登入應連結並把帳號標記為已確認。
        var email = UniqueEmail();
        var localUserId = await RegisterLocalAsync(email);
        Assert.False(await IsEmailConfirmed(localUserId)); // 註冊後預設未確認

        var key = UniqueKey();
        var result = await FindOrCreate(key, email, verified: true);

        Assert.False(result.IsError);
        Assert.Equal(localUserId, result.Value.UserId); // 連結到既有帳號，而非另建新帳號
        Assert.True(await HasLogin(key));
        Assert.True(await IsEmailConfirmed(localUserId)); // 連結後標記為已確認
        Assert.Equal(1, await CountUsersByEmail(email)); // 未產生重複帳號
    }

    [Fact]
    public async Task FindOrCreate_DifferentEmailCasing_LinksToSameAccount()
    {
        // citext + NormalizedEmail：IdP 回報大小寫不同的同一信箱，仍應對應到同一本地帳號。
        var email = UniqueEmail();
        var first = await FindOrCreate(UniqueKey(), email.ToUpperInvariant(), verified: true);
        var second = await FindOrCreate(UniqueKey(), email.ToLowerInvariant(), verified: true);

        Assert.False(first.IsError);
        Assert.False(second.IsError);
        Assert.Equal(first.Value.UserId, second.Value.UserId);
        Assert.Equal(1, await CountUsersByEmail(email));
    }

    [Fact]
    public async Task FindOrCreate_ConcurrentSameExternalLogin_CreatesExactlyOneUser()
    {
        // 同一外部登入的並發請求：可能多筆都通過非原子的存在性檢查，最終由 DB 唯一約束擋下並收斂到同一使用者。
        var email = UniqueEmail();
        var key = UniqueKey();
        _ = Provider; // 先單執行緒建好 DI 容器，避免並發競爭惰性初始化

        var attempts = await Task.WhenAll(
            Enumerable.Range(0, 8).Select(_ => FindOrCreate(key, email, verified: true)));

        Assert.All(attempts, result => Assert.False(result.IsError));
        var userIds = attempts.Select(result => result.Value.UserId).Distinct().ToList();
        Assert.Single(userIds); // 全部收斂到同一使用者
        Assert.Equal(1, await CountUsersByEmail(email)); // 恰好建立一個帳號
        Assert.True(await HasLogin(key));
    }

    /// <summary>每個測試前以 Respawn 清空共用容器的資料，確保測試彼此隔離（xUnit 每個測試方法各建一個類別實例）。</summary>
    public ValueTask InitializeAsync() => fixture.ResetAsync(TestContext.Current.CancellationToken);

    public async ValueTask DisposeAsync()
    {
        if (_provider is not null)
        {
            await _provider.DisposeAsync();
        }
    }
}
