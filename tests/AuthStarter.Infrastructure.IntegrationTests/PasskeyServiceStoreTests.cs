using System.Buffers.Text;
using System.Security.Cryptography;
using AuthStarter.Application.Common.Interfaces;
using AuthStarter.Infrastructure.Crypto;
using AuthStarter.Infrastructure.Identity;
using AuthStarter.Infrastructure.Persistence;
using AuthStarter.Infrastructure.Persistence.Interceptors;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace AuthStarter.Infrastructure.IntegrationTests;

/// <summary>
/// PasskeyService 中<strong>只相依 UserManager（不需 HttpContext/SignInManager）</strong>的儲存面方法
/// （列表／改名／移除）對真實 PostgreSQL 的整合測試：驗證 M8c migration 的 <c>AspNetUserPasskeys</c> 表、
/// passkey 的儲存與查詢、以及 credentialId 的 base64url 來回。passkey 以 UserManager 直接植入
/// （attestation/assertion 的完整密碼學流程需真實 HTTP pipeline，於 Api.IntegrationTests 以 virtual authenticator 驗證）。
/// </summary>
public sealed class PasskeyServiceStoreTests(PostgresFixture fixture) : IAsyncLifetime
{
    private const string Password = "Correct-Horse-Battery-9";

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

    private static string UniqueEmail() => $"passkey-{Guid.NewGuid():N}@example.com";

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

        // PasskeyService 相依 SignInManager（其建構需要 auth scheme provider）。store 面方法（list/rename/remove）
        // 雖只用 UserManager，但 SignInManager 仍須可被建構——加上核心 auth 服務即可（正式環境由 Api 的 AddJwtAuthentication 提供）。
        services.AddAuthentication();

        return services.BuildServiceProvider();
    }

    private async Task<Guid> RegisterAsync(string email)
    {
        await using var scope = Provider.CreateAsyncScope();
        var result = await scope.ServiceProvider.GetRequiredService<IIdentityService>()
            .RegisterAsync(email, Password, TestContext.Current.CancellationToken);
        return result.Value;
    }

    // 直接以 UserManager 植入一把 passkey（模擬 attestation 成功後的儲存），回傳其 base64url credentialId。
    private async Task<string> SeedPasskeyAsync(Guid userId, string? name, bool isBackedUp = false)
    {
        var credentialId = RandomNumberGenerator.GetBytes(32);
        await using var scope = Provider.CreateAsyncScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var user = await userManager.FindByIdAsync(userId.ToString());

        var passkey = new UserPasskeyInfo(
            credentialId,
            publicKey: RandomNumberGenerator.GetBytes(64),
            createdAt: DateTimeOffset.UtcNow,
            signCount: 0,
            transports: ["internal"],
            isUserVerified: true,
            isBackupEligible: isBackedUp,
            isBackedUp: isBackedUp,
            attestationObject: RandomNumberGenerator.GetBytes(16),
            clientDataJson: RandomNumberGenerator.GetBytes(16))
        {
            Name = name,
        };

        var result = await userManager.AddOrUpdatePasskeyAsync(user!, passkey);
        Assert.True(result.Succeeded);
        return Base64Url.EncodeToString(credentialId);
    }

    private async Task<IReadOnlyList<PasskeySummary>> ListAsync(Guid userId)
    {
        await using var scope = Provider.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IPasskeyService>()
            .ListAsync(userId, TestContext.Current.CancellationToken);
    }

    private async Task RenameAsync(Guid userId, string credentialId, string name)
    {
        await using var scope = Provider.CreateAsyncScope();
        var result = await scope.ServiceProvider.GetRequiredService<IPasskeyService>()
            .RenameAsync(userId, credentialId, name, TestContext.Current.CancellationToken);
        Assert.False(result.IsError);
    }

    private async Task<ErrorOr.ErrorOr<ErrorOr.Success>> RemoveAsync(Guid userId, string credentialId)
    {
        await using var scope = Provider.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IPasskeyService>()
            .RemoveAsync(userId, credentialId, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Stored_passkey_is_listed_with_base64url_credentialId()
    {
        var userId = await RegisterAsync(UniqueEmail());
        var credentialId = await SeedPasskeyAsync(userId, "my phone", isBackedUp: true);

        var passkeys = await ListAsync(userId);

        var match = Assert.Single(passkeys);
        Assert.Equal(credentialId, match.CredentialId);
        Assert.Equal("my phone", match.Name);
        Assert.True(match.IsBackedUp);
    }

    [Fact]
    public async Task Rename_changes_the_passkey_name()
    {
        var userId = await RegisterAsync(UniqueEmail());
        var credentialId = await SeedPasskeyAsync(userId, "old name");

        await RenameAsync(userId, credentialId, "new name");

        var passkeys = await ListAsync(userId);
        Assert.Equal("new name", Assert.Single(passkeys).Name);
    }

    [Fact]
    public async Task Remove_deletes_the_passkey()
    {
        var userId = await RegisterAsync(UniqueEmail());
        var credentialId = await SeedPasskeyAsync(userId, "to delete");

        var removed = await RemoveAsync(userId, credentialId);

        Assert.False(removed.IsError);
        Assert.Empty(await ListAsync(userId));
    }

    [Fact]
    public async Task Remove_is_idempotent_for_unknown_credential()
    {
        var userId = await RegisterAsync(UniqueEmail());

        var removed = await RemoveAsync(userId, Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32)));

        Assert.False(removed.IsError);
    }

    [Fact]
    public async Task Multiple_passkeys_are_all_listed()
    {
        var userId = await RegisterAsync(UniqueEmail());
        await SeedPasskeyAsync(userId, "laptop");
        await SeedPasskeyAsync(userId, "phone");

        var passkeys = await ListAsync(userId);

        Assert.Equal(2, passkeys.Count);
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
