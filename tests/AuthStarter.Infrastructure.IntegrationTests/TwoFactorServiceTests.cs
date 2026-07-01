using System.Globalization;
using System.Security.Cryptography;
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
/// TwoFactorService 對真實 PostgreSQL + ASP.NET Core Identity stack 的整合測試。涵蓋：設定→以真實 TOTP 確認啟用、
/// 一次性 recovery codes、登入第二階段驗證（TOTP 與 recovery code 單次使用）、停用、重產 recovery codes，以及
/// 「已啟用不得重新設定」「未啟用停用為冪等」等狀態機規則。有效的 TOTP code 由同一個 UserManager 產生
/// （<c>GenerateTwoFactorTokenAsync</c>），免去在測試中自行實作 RFC 6238。
/// </summary>
public sealed class TwoFactorServiceTests(PostgresFixture fixture) : IAsyncLifetime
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

    private static string UniqueEmail() => $"2fa-{Guid.NewGuid():N}@example.com";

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

        var provider = services.BuildServiceProvider();
        return provider;
    }

    // ── 每個操作一個 scope（模擬 per-request）──────────────────────────────────
    private async Task<Guid> RegisterAsync(string email)
    {
        await using var scope = Provider.CreateAsyncScope();
        var result = await scope.ServiceProvider.GetRequiredService<IIdentityService>()
            .RegisterAsync(email, Password, TestContext.Current.CancellationToken);
        return result.Value;
    }

    private async Task<ErrorOr<TwoFactorEnrollment>> StartAsync(Guid userId)
    {
        await using var scope = Provider.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ITwoFactorService>()
            .StartEnrollmentAsync(userId, TestContext.Current.CancellationToken);
    }

    private async Task<ErrorOr<IReadOnlyList<string>>> ConfirmAsync(Guid userId, string code)
    {
        await using var scope = Provider.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ITwoFactorService>()
            .ConfirmEnrollmentAsync(userId, code, TestContext.Current.CancellationToken);
    }

    private async Task<ErrorOr<Success>> DisableAsync(Guid userId, string code)
    {
        await using var scope = Provider.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ITwoFactorService>()
            .DisableAsync(userId, code, TestContext.Current.CancellationToken);
    }

    private async Task<ErrorOr<TwoFactorStatus>> StatusAsync(Guid userId)
    {
        await using var scope = Provider.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ITwoFactorService>()
            .GetStatusAsync(userId, TestContext.Current.CancellationToken);
    }

    private async Task<ErrorOr<IReadOnlyList<string>>> RegenerateAsync(Guid userId, string code)
    {
        await using var scope = Provider.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ITwoFactorService>()
            .RegenerateRecoveryCodesAsync(userId, code, TestContext.Current.CancellationToken);
    }

    private async Task<ErrorOr<Guid>> VerifyLoginAsync(Guid userId, string code, bool isRecovery)
    {
        await using var scope = Provider.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ITwoFactorService>()
            .VerifyForLoginAsync(userId, code, isRecovery, TestContext.Current.CancellationToken);
    }

    private async Task<bool> IsEnabledAsync(Guid userId)
    {
        await using var scope = Provider.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ITwoFactorService>()
            .IsEnabledAsync(userId, TestContext.Current.CancellationToken);
    }

    private async Task<int> AccessFailedCountAsync(Guid userId)
    {
        await using var scope = Provider.CreateAsyncScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var user = await userManager.FindByIdAsync(userId.ToString());
        return await userManager.GetAccessFailedCountAsync(user!);
    }

    // 取得使用者的 authenticator 共享密鑰，並依 RFC 6238 自行計算當下有效的 TOTP code。
    // （不能用 UserManager.GenerateTwoFactorTokenAsync(..,"Authenticator") —— authenticator provider 只「驗證」、
    //  不「產生」code，code 本應由使用者的驗證器 app 算出；故測試端自行以同一把密鑰計算。）
    private async Task<string> CurrentTotpAsync(Guid userId)
    {
        await using var scope = Provider.CreateAsyncScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var user = await userManager.FindByIdAsync(userId.ToString());
        var key = await userManager.GetAuthenticatorKeyAsync(user!);
        return ComputeTotp(key!);
    }

    // RFC 6238 TOTP：HMAC-SHA1、30 秒時間步、6 位數，與 Identity 的 AuthenticatorTokenProvider（預設 SHA1）相符。
    private static string ComputeTotp(string base32Key)
    {
        var keyBytes = Base32Decode(base32Key);
        var timestep = (long)((DateTimeOffset.UtcNow - DateTimeOffset.UnixEpoch).TotalSeconds / 30);

        var counter = new byte[8];
        var value = timestep;
        for (var i = 7; i >= 0; i--)
        {
            counter[i] = (byte)(value & 0xff);
            value >>= 8;
        }

#pragma warning disable CA5350 // RFC 6238 TOTP 規定使用 HMAC-SHA1（驗證器 app 預設亦為 SHA1）；此為測試端計算合法 code
        using var hmac = new HMACSHA1(keyBytes);
#pragma warning restore CA5350
        var hash = hmac.ComputeHash(counter);

        var offset = hash[^1] & 0x0f;
        var binary = ((hash[offset] & 0x7f) << 24)
            | ((hash[offset + 1] & 0xff) << 16)
            | ((hash[offset + 2] & 0xff) << 8)
            | (hash[offset + 3] & 0xff);

        return (binary % 1_000_000).ToString("D6", CultureInfo.InvariantCulture);
    }

    // RFC 4648 Base32 解碼（大寫、無 padding），對應 Identity 產生的 authenticator 共享密鑰格式。
    private static byte[] Base32Decode(string input)
    {
        const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
        var normalized = input.Trim().TrimEnd('=').ToUpperInvariant();

        var bits = 0;
        var accumulator = 0;
        var output = new List<byte>(normalized.Length * 5 / 8);
        foreach (var c in normalized)
        {
            var index = alphabet.IndexOf(c, StringComparison.Ordinal);
            if (index < 0)
            {
                continue;
            }

            accumulator = (accumulator << 5) | index;
            bits += 5;
            if (bits >= 8)
            {
                output.Add((byte)((accumulator >> (bits - 8)) & 0xff));
                bits -= 8;
            }
        }

        return [.. output];
    }

    // 由有效 TOTP 衍生一個保證不同的 6 碼（翻第一位數），用於「錯誤 code」測試。
    private static string WrongCodeFrom(string totp)
    {
        var chars = totp.ToCharArray();
        chars[0] = chars[0] == '0' ? '1' : '0';
        return new string(chars);
    }

    // 設定並啟用 2FA，回傳 recovery codes（供後續測試使用）。
    private async Task<IReadOnlyList<string>> EnableAsync(Guid userId)
    {
        var start = await StartAsync(userId);
        Assert.False(start.IsError);
        var totp = await CurrentTotpAsync(userId);
        var confirm = await ConfirmAsync(userId, totp);
        Assert.False(confirm.IsError);
        return confirm.Value;
    }

    // ── 測試 ───────────────────────────────────────────────────────────────
    [Fact]
    public async Task Enroll_Confirm_EnablesAndReturnsTenRecoveryCodes()
    {
        var userId = await RegisterAsync(UniqueEmail());

        var codes = await EnableAsync(userId);

        Assert.Equal(10, codes.Count);
        Assert.True(await IsEnabledAsync(userId));

        var status = await StatusAsync(userId);
        Assert.False(status.IsError);
        Assert.True(status.Value.IsEnabled);
        Assert.Equal(10, status.Value.RemainingRecoveryCodes);
    }

    [Fact]
    public async Task Confirm_WithInvalidCode_FailsValidation_AndStaysDisabled()
    {
        var userId = await RegisterAsync(UniqueEmail());
        await StartAsync(userId);
        var totp = await CurrentTotpAsync(userId);

        var confirm = await ConfirmAsync(userId, WrongCodeFrom(totp));

        Assert.True(confirm.IsError);
        Assert.Equal(ErrorType.Validation, confirm.FirstError.Type);
        Assert.Equal("two_factor.invalid_code", confirm.FirstError.Code);
        Assert.False(await IsEnabledAsync(userId));
    }

    [Fact]
    public async Task StartEnrollment_WhenAlreadyEnabled_ReturnsConflict()
    {
        var userId = await RegisterAsync(UniqueEmail());
        await EnableAsync(userId);

        var start = await StartAsync(userId);

        Assert.True(start.IsError);
        Assert.Equal(ErrorType.Conflict, start.FirstError.Type);
        Assert.Equal("two_factor.already_enabled", start.FirstError.Code);
    }

    [Fact]
    public async Task VerifyForLogin_WithValidTotp_ReturnsUserId()
    {
        var userId = await RegisterAsync(UniqueEmail());
        await EnableAsync(userId);

        var totp = await CurrentTotpAsync(userId);
        var result = await VerifyLoginAsync(userId, totp, isRecovery: false);

        Assert.False(result.IsError);
        Assert.Equal(userId, result.Value);
    }

    [Fact]
    public async Task VerifyForLogin_WithInvalidTotp_ReturnsUnauthorized()
    {
        var userId = await RegisterAsync(UniqueEmail());
        await EnableAsync(userId);
        var totp = await CurrentTotpAsync(userId);

        var result = await VerifyLoginAsync(userId, WrongCodeFrom(totp), isRecovery: false);

        Assert.True(result.IsError);
        Assert.Equal(ErrorType.Unauthorized, result.FirstError.Type);
        Assert.Equal("two_factor.invalid_code", result.FirstError.Code);
    }

    [Fact]
    public async Task VerifyForLogin_WithRecoveryCode_Works_AndIsSingleUse()
    {
        var userId = await RegisterAsync(UniqueEmail());
        var codes = await EnableAsync(userId);
        var recovery = codes[0];

        var first = await VerifyLoginAsync(userId, recovery, isRecovery: true);
        Assert.False(first.IsError);
        Assert.Equal(userId, first.Value);

        // 同一組 recovery code 不可重複使用。
        var second = await VerifyLoginAsync(userId, recovery, isRecovery: true);
        Assert.True(second.IsError);
        Assert.Equal("two_factor.invalid_code", second.FirstError.Code);
    }

    [Fact]
    public async Task Disable_WithValidCode_DisablesTwoFactor()
    {
        var userId = await RegisterAsync(UniqueEmail());
        await EnableAsync(userId);

        var totp = await CurrentTotpAsync(userId);
        var disable = await DisableAsync(userId, totp);

        Assert.False(disable.IsError);
        Assert.False(await IsEnabledAsync(userId));
    }

    [Fact]
    public async Task Disable_WhenNotEnabled_IsIdempotentSuccess()
    {
        var userId = await RegisterAsync(UniqueEmail());

        var disable = await DisableAsync(userId, "000000");

        Assert.False(disable.IsError);
        Assert.False(await IsEnabledAsync(userId));
    }

    [Fact]
    public async Task RegenerateRecoveryCodes_ReplacesWithTenNewCodes()
    {
        var userId = await RegisterAsync(UniqueEmail());
        await EnableAsync(userId);

        var totp = await CurrentTotpAsync(userId);
        var regenerated = await RegenerateAsync(userId, totp);

        Assert.False(regenerated.IsError);
        Assert.Equal(10, regenerated.Value.Count);

        var status = await StatusAsync(userId);
        Assert.Equal(10, status.Value.RemainingRecoveryCodes);
    }

    [Fact]
    public async Task SecondFactorVerification_ResetsAccessFailedCount_OnSuccess()
    {
        // 對抗式審查 finding（low）：disable／regenerate 的第二因素驗證須與 VerifyForLogin 一致——
        // 失敗計入 lockout、成功清除累積失敗。以 regenerate 路徑驗證（與 disable 共用同一 helper）。
        var userId = await RegisterAsync(UniqueEmail());
        await EnableAsync(userId);
        var totp = await CurrentTotpAsync(userId);

        var failed = await RegenerateAsync(userId, WrongCodeFrom(totp));
        Assert.True(failed.IsError);
        Assert.Equal(1, await AccessFailedCountAsync(userId)); // 失敗計入

        var succeeded = await RegenerateAsync(userId, await CurrentTotpAsync(userId));
        Assert.False(succeeded.IsError);
        Assert.Equal(0, await AccessFailedCountAsync(userId)); // 成功清除（修正前不會歸零）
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
