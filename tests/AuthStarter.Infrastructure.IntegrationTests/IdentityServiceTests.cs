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
/// IdentityService 對真實 PostgreSQL + ASP.NET Core Identity stack 的整合測試。聚焦面試核心：
/// 密碼以自訂 Argon2id 雜湊儲存（絕不存明文）、信箱重複由 DB 唯一索引擋下、帳號鎖定、透明重雜湊，
/// 以及登入失敗一律回傳通用錯誤（防列舉）。
/// <para>
/// 每個邏輯操作都各自開一個 DI scope（新的 <see cref="UserManager{TUser}"/> + <see cref="AppDbContext"/>），
/// 刻意模擬正式環境「每個 HTTP 請求一個 scoped 服務」的邊界。Argon2 成本參數刻意調到地板值以加速測試。
/// </para>
/// </summary>
public sealed class IdentityServiceTests(PostgresFixture fixture) : IAsyncLifetime
{
    // 滿足 Identity 預設密碼政策：長度 >= 12、含大寫、小寫與數字（RequireNonAlphanumeric 已關閉）。
    private const string Password = "Correct-Horse-Battery-9";

    // 測試用的 Argon2 地板參數（m=8 KiB、t=1、p=1）——遠低於正式環境，純粹為了讓測試跑得快。
    private static readonly PasswordHashingOptions FastHashing = new()
    {
        MemorySizeKib = 8,
        Iterations = 1,
        DegreeOfParallelism = 1,
        SaltSizeBytes = 16,
        HashSizeBytes = 32,
    };

    private readonly List<ServiceProvider> _providers = [];
    private ServiceProvider? _provider;

    // 主 provider（弱參數）首次使用時才建立（主建構式無法直接呼叫實例方法，故採惰性建立）。
    private ServiceProvider Provider => _provider ??= BuildProvider(FastHashing);

    private static string UniqueEmail() => $"user-{Guid.NewGuid():N}@example.com";

    private ServiceProvider BuildProvider(PasswordHashingOptions hashing)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(TimeProvider.System);

        services.AddDbContext<AppDbContext>(options => options
            .UseNpgsql(fixture.DataSource, npgsql => npgsql.MigrationsAssembly(typeof(AppDbContext).Assembly.FullName))
            .AddInterceptors(new AuditSaveChangesInterceptor(TimeProvider.System)));
        services.AddScoped<IAppDbContext>(serviceProvider => serviceProvider.GetRequiredService<AppDbContext>());

        // 我們的 Argon2id 雜湊器作為 IPasswordHasher<AppUser>，在 AddIdentityStore 之前註冊，
        // 讓 Identity 的 TryAdd 保留我們的版本（與正式環境的註冊順序一致）。
        services.Configure<CryptoOptions>(options => options.PasswordHashing = hashing);
        services.AddSingleton<IPasswordHasher<AppUser>, Argon2PasswordHasher>();

        // AddIdentityCore + roles + EF stores，並註冊 IIdentityService（受測對象）。空設定即可（passkey ServerDomain 等非必要）。
        services.AddIdentityStore(new ConfigurationBuilder().Build());

        var provider = services.BuildServiceProvider();
        _providers.Add(provider);
        return provider;
    }

    // ── 每個操作一個 scope（模擬 per-request）──────────────────────────────────
    private async Task<ErrorOr<Guid>> RegisterAsync(string email, string password)
    {
        await using var scope = Provider.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IIdentityService>()
            .RegisterAsync(email, password, TestContext.Current.CancellationToken);
    }

    private async Task<ErrorOr<AuthenticatedUser>> ValidateAsync(string email, string password, ServiceProvider? provider = null)
    {
        await using var scope = (provider ?? Provider).CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IIdentityService>()
            .ValidateCredentialsAsync(email, password, TestContext.Current.CancellationToken);
    }

    private async Task<IReadOnlyList<string>> GetRolesAsync(Guid userId)
    {
        await using var scope = Provider.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IIdentityService>()
            .GetRolesAsync(userId, TestContext.Current.CancellationToken);
    }

    private async Task AssignRoleAsync(Guid userId, string role)
    {
        await using var scope = Provider.CreateAsyncScope();
        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<AppRole>>();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();

        if (!await roleManager.RoleExistsAsync(role))
        {
            await roleManager.CreateAsync(new AppRole { Name = role });
        }

        var user = await userManager.FindByIdAsync(userId.ToString());
        await userManager.AddToRoleAsync(user!, role);
    }

    private async Task<string?> GetStoredHashAsync(Guid userId)
    {
        await using var scope = Provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var user = await db.Users.AsNoTracking()
            .FirstAsync(u => u.Id == userId, TestContext.Current.CancellationToken);
        return user.PasswordHash;
    }

    private async Task<EmailConfirmationTicket?> CreateEmailConfirmationTokenAsync(string email)
    {
        await using var scope = Provider.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IIdentityService>()
            .CreateEmailConfirmationTokenAsync(email, TestContext.Current.CancellationToken);
    }

    private async Task<ErrorOr<Success>> ConfirmEmailAsync(Guid userId, string token)
    {
        await using var scope = Provider.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IIdentityService>()
            .ConfirmEmailAsync(userId, token, TestContext.Current.CancellationToken);
    }

    private async Task<PasswordResetTicket?> CreatePasswordResetTokenAsync(string email)
    {
        await using var scope = Provider.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IIdentityService>()
            .CreatePasswordResetTokenAsync(email, TestContext.Current.CancellationToken);
    }

    private async Task<ErrorOr<Guid>> ResetPasswordAsync(string email, string token, string newPassword)
    {
        await using var scope = Provider.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IIdentityService>()
            .ResetPasswordAsync(email, token, newPassword, TestContext.Current.CancellationToken);
    }

    // 便利：跑完整的信箱確認流程（產生 token → 確認），供需要「已確認帳號」的登入測試使用。
    private async Task ConfirmEmailOf(string email)
    {
        var ticket = await CreateEmailConfirmationTokenAsync(email);
        Assert.NotNull(ticket);
        var result = await ConfirmEmailAsync(ticket!.UserId, ticket.Token);
        Assert.False(result.IsError);
    }

    // ── 測試 ───────────────────────────────────────────────────────────────
    [Fact]
    public async Task RegisterAsync_StoresArgon2idHash_NeverPlaintext()
    {
        var email = UniqueEmail();

        var result = await RegisterAsync(email, Password);

        Assert.False(result.IsError);
        var hash = await GetStoredHashAsync(result.Value);
        Assert.NotNull(hash);
        Assert.StartsWith("$argon2id$", hash); // PHC 編碼，確認用的是我們的 Argon2id 雜湊器
        Assert.DoesNotContain(Password, hash);  // 絕不含明文
    }

    [Fact]
    public async Task RegisterAsync_DuplicateEmail_ReturnsConflict()
    {
        var email = UniqueEmail();

        var first = await RegisterAsync(email, Password);
        var second = await RegisterAsync(email, Password);

        Assert.False(first.IsError);
        Assert.True(second.IsError);
        Assert.Equal(ErrorType.Conflict, second.FirstError.Type);
        Assert.Equal("identity.duplicate_email", second.FirstError.Code);
    }

    [Fact]
    public async Task RegisterAsync_ConcurrentSameEmail_ExactlyOneSucceeds_RestConflictNotThrow()
    {
        // 同一信箱的並發註冊：UserValidator 的非原子唯一性檢查可能讓多筆都通過，最終由 DB 唯一索引擋下。
        // 期望恰好一筆成功，其餘一律得到通用的 duplicate_email Conflict（而非未處理例外造成的 500）。
        var email = UniqueEmail();
        _ = Provider; // 先單執行緒建好 DI 容器，避免並發首次存取競爭惰性初始化

        var attempts = await Task.WhenAll(
            Enumerable.Range(0, 8).Select(_ => RegisterAsync(email, Password)));

        Assert.Equal(1, attempts.Count(result => !result.IsError));
        Assert.All(
            attempts.Where(result => result.IsError),
            result =>
            {
                Assert.Equal(ErrorType.Conflict, result.FirstError.Type);
                Assert.Equal("identity.duplicate_email", result.FirstError.Code);
            });
    }

    [Fact]
    public async Task ValidateCredentialsAsync_CorrectPassword_ReturnsUserWithRoles()
    {
        var email = UniqueEmail();
        var registered = await RegisterAsync(email, Password);
        await AssignRoleAsync(registered.Value, "Admin");
        await ConfirmEmailOf(email); // RequireConfirmedEmail=true：未確認無法登入

        var result = await ValidateAsync(email, Password);

        Assert.False(result.IsError);
        Assert.Equal(registered.Value, result.Value.UserId);
        Assert.Contains("Admin", result.Value.Roles);
    }

    [Fact]
    public async Task ValidateCredentialsAsync_WrongPassword_ReturnsGenericUnauthorized()
    {
        var email = UniqueEmail();
        await RegisterAsync(email, Password);

        var result = await ValidateAsync(email, "wrong-password-000");

        Assert.True(result.IsError);
        Assert.Equal(ErrorType.Unauthorized, result.FirstError.Type);
        Assert.Equal("auth.invalid_credentials", result.FirstError.Code);
    }

    [Fact]
    public async Task ValidateCredentialsAsync_UnknownEmail_ReturnsGenericUnauthorized()
    {
        var result = await ValidateAsync(UniqueEmail(), Password);

        Assert.True(result.IsError);
        Assert.Equal("auth.invalid_credentials", result.FirstError.Code);
    }

    [Fact]
    public async Task ValidateCredentialsAsync_LocksOutAfterMaxFailedAttempts()
    {
        var email = UniqueEmail();
        await RegisterAsync(email, Password);

        // 連續 5 次密碼錯誤（= IdentityOptions.Lockout.MaxFailedAccessAttempts），達門檻即鎖定。
        for (var attempt = 0; attempt < 5; attempt++)
        {
            var wrong = await ValidateAsync(email, "wrong-password-000");
            Assert.True(wrong.IsError);
        }

        // 即使現在帶正確密碼，帳號已鎖定 → 仍回通用未授權（尊重 Identity 帳號鎖定）。
        var locked = await ValidateAsync(email, Password);

        Assert.True(locked.IsError);
        Assert.Equal("auth.invalid_credentials", locked.FirstError.Code);
    }

    [Fact]
    public async Task GetRolesAsync_ReturnsAssignedRoles()
    {
        var email = UniqueEmail();
        var registered = await RegisterAsync(email, Password);
        await AssignRoleAsync(registered.Value, "Admin");

        var roles = await GetRolesAsync(registered.Value);

        Assert.Contains("Admin", roles);
    }

    [Fact]
    public async Task GetRolesAsync_UnknownUser_ReturnsEmpty()
    {
        var roles = await GetRolesAsync(Guid.NewGuid());

        Assert.Empty(roles);
    }

    [Fact]
    public async Task ValidateCredentialsAsync_TransparentlyRehashes_WhenStoredHashWeakerThanTarget()
    {
        var email = UniqueEmail();
        var registered = await RegisterAsync(email, Password); // 以弱參數雜湊
        await ConfirmEmailOf(email); // RequireConfirmedEmail=true：未確認無法登入
        var originalHash = await GetStoredHashAsync(registered.Value);

        // 以「更強」參數的 provider 驗證：雜湊比對成功，但偵測到成本不足 → 透明重雜湊並更新儲存值。
        var strongerProvider = BuildProvider(new PasswordHashingOptions
        {
            MemorySizeKib = 16,
            Iterations = 2,
            DegreeOfParallelism = 1,
            SaltSizeBytes = 16,
            HashSizeBytes = 32,
        });

        var result = await ValidateAsync(email, Password, strongerProvider);

        Assert.False(result.IsError);
        var rehashed = await GetStoredHashAsync(registered.Value);
        Assert.NotEqual(originalHash, rehashed); // 已被重雜湊為更強的參數
    }

    // ── M8a：信箱確認 ────────────────────────────────────────────────────────
    [Fact]
    public async Task ValidateCredentialsAsync_UnconfirmedEmail_ReturnsGenericUnauthorized()
    {
        // 密碼正確但信箱未確認 → 仍回通用未授權（不洩漏「帳號存在且密碼正確但未確認」）。
        var email = UniqueEmail();
        await RegisterAsync(email, Password);

        var result = await ValidateAsync(email, Password);

        Assert.True(result.IsError);
        Assert.Equal(ErrorType.Unauthorized, result.FirstError.Type);
        Assert.Equal("auth.invalid_credentials", result.FirstError.Code);
    }

    [Fact]
    public async Task ConfirmEmail_ThenLogin_Succeeds()
    {
        var email = UniqueEmail();
        await RegisterAsync(email, Password);
        await ConfirmEmailOf(email);

        var result = await ValidateAsync(email, Password);

        Assert.False(result.IsError);
    }

    [Fact]
    public async Task CreateEmailConfirmationTokenAsync_AlreadyConfirmed_ReturnsNull()
    {
        var email = UniqueEmail();
        await RegisterAsync(email, Password);
        await ConfirmEmailOf(email);

        // 已確認 → 回 null（呼叫端據此回通用訊息，不重寄）。
        var ticket = await CreateEmailConfirmationTokenAsync(email);

        Assert.Null(ticket);
    }

    [Fact]
    public async Task CreateEmailConfirmationTokenAsync_UnknownEmail_ReturnsNull()
    {
        var ticket = await CreateEmailConfirmationTokenAsync(UniqueEmail());

        Assert.Null(ticket);
    }

    [Fact]
    public async Task ConfirmEmailAsync_InvalidToken_ReturnsGenericError()
    {
        var email = UniqueEmail();
        var registered = await RegisterAsync(email, Password);

        var result = await ConfirmEmailAsync(registered.Value, "not-a-valid-token");

        Assert.True(result.IsError);
        Assert.Equal("auth.invalid_confirmation_token", result.FirstError.Code);
    }

    [Fact]
    public async Task ConfirmEmailAsync_UnknownUser_ReturnsGenericError()
    {
        var result = await ConfirmEmailAsync(Guid.NewGuid(), "any-token");

        Assert.True(result.IsError);
        Assert.Equal("auth.invalid_confirmation_token", result.FirstError.Code);
    }

    // ── M8a：密碼重設 ────────────────────────────────────────────────────────
    [Fact]
    public async Task CreatePasswordResetTokenAsync_UnconfirmedEmail_ReturnsNull()
    {
        // 未確認的信箱不寄重設信（避免把重設連結寄到未驗證的位址）。
        var email = UniqueEmail();
        await RegisterAsync(email, Password);

        var ticket = await CreatePasswordResetTokenAsync(email);

        Assert.Null(ticket);
    }

    [Fact]
    public async Task CreatePasswordResetTokenAsync_UnknownEmail_ReturnsNull()
    {
        var ticket = await CreatePasswordResetTokenAsync(UniqueEmail());

        Assert.Null(ticket);
    }

    [Fact]
    public async Task ResetPasswordAsync_ValidToken_ChangesPassword()
    {
        const string newPassword = "Brand-New-Password-7";
        var email = UniqueEmail();
        await RegisterAsync(email, Password);
        await ConfirmEmailOf(email);

        var ticket = await CreatePasswordResetTokenAsync(email);
        Assert.NotNull(ticket);

        var reset = await ResetPasswordAsync(email, ticket!.Token, newPassword);
        Assert.False(reset.IsError);

        // 舊密碼失效、新密碼可登入（帳號已確認）。
        var oldLogin = await ValidateAsync(email, Password);
        Assert.True(oldLogin.IsError);

        var newLogin = await ValidateAsync(email, newPassword);
        Assert.False(newLogin.IsError);
    }

    [Fact]
    public async Task ResetPasswordAsync_InvalidToken_ReturnsGenericError()
    {
        var email = UniqueEmail();
        await RegisterAsync(email, Password);
        await ConfirmEmailOf(email);

        var result = await ResetPasswordAsync(email, "not-a-valid-token", "Brand-New-Password-7");

        Assert.True(result.IsError);
        Assert.Equal("auth.invalid_reset_token", result.FirstError.Code);
    }

    [Fact]
    public async Task ResetPasswordAsync_UnknownEmail_ReturnsGenericError()
    {
        var result = await ResetPasswordAsync(UniqueEmail(), "any-token", "Brand-New-Password-7");

        Assert.True(result.IsError);
        Assert.Equal("auth.invalid_reset_token", result.FirstError.Code);
    }

    [Fact]
    public async Task ResetPasswordAsync_ClearsLockout_LockedAccountCanLoginWithNewPasswordImmediately()
    {
        // 對抗式審查 finding（medium）：密碼重設是帳號遭盜用後的官方復原路徑，必須一併解除 lockout，
        // 否則被鎖定的帳號重設成功後在鎖定窗內仍無法登入。
        const string newPassword = "Brand-New-Password-7";
        var email = UniqueEmail();
        await RegisterAsync(email, Password);
        await ConfirmEmailOf(email);

        // 連續 5 次錯密碼 → 帳號鎖定（達 MaxFailedAccessAttempts）。
        for (var attempt = 0; attempt < 5; attempt++)
        {
            await ValidateAsync(email, "wrong-password-000");
        }

        var lockedLogin = await ValidateAsync(email, Password);
        Assert.True(lockedLogin.IsError); // 先確認帳號確實已鎖定

        // 走密碼重設復原路徑。
        var ticket = await CreatePasswordResetTokenAsync(email);
        Assert.NotNull(ticket);
        var reset = await ResetPasswordAsync(email, ticket!.Token, newPassword);
        Assert.False(reset.IsError);

        // 重設成功應一併解除 lockout：立刻以新密碼登入應成功（不被鎖定窗擋下）。
        var login = await ValidateAsync(email, newPassword);
        Assert.False(login.IsError);
    }

    /// <summary>每個測試前以 Respawn 清空共用容器的資料，確保測試彼此隔離（xUnit 每個測試方法各建一個類別實例）。</summary>
    public ValueTask InitializeAsync() => fixture.ResetAsync(TestContext.Current.CancellationToken);

    public async ValueTask DisposeAsync()
    {
        foreach (var provider in _providers)
        {
            await provider.DisposeAsync();
        }
    }
}
