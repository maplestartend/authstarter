using System.Text;
using AuthStarter.Application.Common.Interfaces;
using AuthStarter.Application.Common.Pagination;
using AuthStarter.Application.Users.Common;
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
/// UserProfileService（M9b）對真實 PostgreSQL + Identity stack 的整合測試。聚焦核心行為：
/// (1) PII 以 AES-GCM 密文靜態落地（直接查 DB 的 bytea 確認非明文）、round-trip 解密還原；
/// (2) 完整取代語意（null＝清空，連同 blind index）；(3) 管理員 keyset 分頁不重不漏；
/// (4) 以姓名 <strong>blind index</strong> 精確查詢加密欄（含大小寫不敏感）。
/// <para>每個操作各開一個 DI scope，模擬 per-request 邊界（同 <see cref="IdentityServiceTests"/>）。</para>
/// </summary>
public sealed class UserProfileServiceTests(PostgresFixture fixture) : IAsyncLifetime
{
    // 與 Application 的 UserProfileFields 同值（該常數為 internal、不可跨組件參考）；本測試直接驅動 service，
    // 欄位名只需在 encrypt/decrypt 間一致即可。
    private const string NameField = "user.full_name";
    private const string DobField = "user.date_of_birth";

    private static readonly IConfiguration CryptoConfig = new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?> { ["Crypto:AllowEphemeralDevelopmentKeys"] = "true" })
        .Build();

    private ServiceProvider? _provider;
    private ServiceProvider Provider => _provider ??= BuildProvider();

    private IFieldEncryptor Encryptor => Provider.GetRequiredService<IFieldEncryptor>();

    private IBlindIndex BlindIndex => Provider.GetRequiredService<IBlindIndex>();

    private static string UniqueEmail() => $"profile-{Guid.NewGuid():N}@example.com";

    private ServiceProvider BuildProvider()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(TimeProvider.System);

        services.AddDbContext<AppDbContext>(options => options
            .UseNpgsql(fixture.DataSource, npgsql => npgsql.MigrationsAssembly(typeof(AppDbContext).Assembly.FullName))
            .AddInterceptors(new AuditSaveChangesInterceptor(TimeProvider.System)));
        services.AddScoped<IAppDbContext>(serviceProvider => serviceProvider.GetRequiredService<AppDbContext>());

        // 真實的 crypto 轉接器（ephemeral 金鑰）——測試以此產生要交給 service 持久化的密文與 blind index。
        services.AddCrypto(CryptoConfig);
        services.AddIdentityStore(CryptoConfig);

        return services.BuildServiceProvider();
    }

    // ── 操作輔助（每個一個 scope）─────────────────────────────────────────────
    private async Task<Guid> SeedUserAsync()
    {
        await using var scope = Provider.CreateAsyncScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var email = UniqueEmail();
        var user = new AppUser { UserName = email, Email = email, EmailConfirmed = true };
        var result = await userManager.CreateAsync(user);
        Assert.True(result.Succeeded);
        return user.Id;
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

    private async Task<UserProfileData?> GetAsync(Guid userId)
    {
        await using var scope = Provider.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IUserProfileService>()
            .GetProfileAsync(userId, TestContext.Current.CancellationToken);
    }

    private async Task<ErrorOr<Success>> UpdateAsync(Guid userId, UserProfileUpdate update)
    {
        await using var scope = Provider.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IUserProfileService>()
            .UpdateProfileAsync(userId, update, TestContext.Current.CancellationToken);
    }

    private async Task<KeysetPage<UserSummary>> ListAsync(
        KeysetCursor? cursor, int limit, byte[]? fullNameBlindIndex)
    {
        await using var scope = Provider.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IUserProfileService>()
            .ListUsersAsync(cursor, limit, fullNameBlindIndex, TestContext.Current.CancellationToken);
    }

    // ── 測試 ───────────────────────────────────────────────────────────────
    [Fact]
    public async Task UpdateThenGet_RoundTripsEncryptedPii()
    {
        var userId = await SeedUserAsync();
        var update = new UserProfileUpdate(
            Encryptor.Encrypt(NameField, "Ada Lovelace"),
            BlindIndex.Compute("Ada Lovelace"),
            Encryptor.Encrypt(DobField, "1815-12-10"));

        var updated = await UpdateAsync(userId, update);
        Assert.False(updated.IsError);

        var data = await GetAsync(userId);
        Assert.NotNull(data);
        Assert.NotNull(data!.FullName);
        Assert.NotNull(data.DateOfBirth);
        Assert.Equal("Ada Lovelace", Encryptor.Decrypt(NameField, data.FullName!));
        Assert.Equal("1815-12-10", Encryptor.Decrypt(DobField, data.DateOfBirth!));
    }

    [Fact]
    public async Task UpdatedPii_IsStoredAsCiphertext_NotPlaintext()
    {
        const string secretName = "Top-Secret-Real-Name";
        var userId = await SeedUserAsync();
        await UpdateAsync(userId, new UserProfileUpdate(
            Encryptor.Encrypt(NameField, secretName), BlindIndex.Compute(secretName), null));

        await using var scope = Provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var user = await db.Users.AsNoTracking().FirstAsync(u => u.Id == userId, TestContext.Current.CancellationToken);

        var cipher = user.FullName!.ToCipher();
        Assert.DoesNotContain(
            Convert.ToHexString(Encoding.UTF8.GetBytes(secretName)),
            Convert.ToHexString(cipher),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task Update_WithNulls_ClearsPii_AndBlindIndex()
    {
        var userId = await SeedUserAsync();
        await UpdateAsync(userId, new UserProfileUpdate(
            Encryptor.Encrypt(NameField, "Temp"), BlindIndex.Compute("Temp"), Encryptor.Encrypt(DobField, "2000-01-01")));

        // 完整取代：以全 null 清空。
        var cleared = await UpdateAsync(userId, new UserProfileUpdate(null, null, null));
        Assert.False(cleared.IsError);

        var data = await GetAsync(userId);
        Assert.NotNull(data);
        Assert.Null(data!.FullName);
        Assert.Null(data.DateOfBirth);

        // blind index 欄位也應一併清為 NULL（否則搜尋仍會命中已清空姓名的使用者）。
        await using var scope = Provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var user = await db.Users.AsNoTracking().FirstAsync(u => u.Id == userId, TestContext.Current.CancellationToken);
        Assert.Null(user.FullNameBlindIndex);
    }

    [Fact]
    public async Task Get_UnknownUser_ReturnsNull()
    {
        var data = await GetAsync(Guid.NewGuid());
        Assert.Null(data);
    }

    [Fact]
    public async Task Update_UnknownUser_ReturnsNotFound()
    {
        var result = await UpdateAsync(Guid.NewGuid(), new UserProfileUpdate(null, null, null));
        Assert.True(result.IsError);
        Assert.Equal(ErrorType.NotFound, result.FirstError.Type);
        Assert.Equal("user.not_found", result.FirstError.Code);
    }

    [Fact]
    public async Task List_ByBlindIndex_FindsOnlyMatchingUser_CaseInsensitive()
    {
        // 以唯一姓名隔離本測試的資料（共用 DB 內有其他測試的使用者）。
        var name = $"Grace-{Guid.NewGuid():N}";
        var matchId = await SeedUserAsync();
        await UpdateAsync(matchId, new UserProfileUpdate(Encryptor.Encrypt(NameField, name), BlindIndex.Compute(name), null));

        var otherId = await SeedUserAsync();
        await UpdateAsync(otherId, new UserProfileUpdate(
            Encryptor.Encrypt(NameField, "Someone Else"), BlindIndex.Compute("Someone Else"), null));

        // 以小寫搜尋：HmacBlindIndex 正規化為 Trim+ToUpper，故大小寫不敏感、應仍命中。
        var page = await ListAsync(cursor: null, limit: 50, fullNameBlindIndex: BlindIndex.Compute(name.ToLowerInvariant()));

        Assert.Single(page.Items);
        Assert.Equal(matchId, page.Items[0].Id);
    }

    [Fact]
    public async Task List_PagesThroughFilteredSet_NoDuplicatesNoGaps()
    {
        // 同一姓名（同一 blind index）的一組使用者，藉 blind index 過濾隔離後翻頁。
        var marker = $"PageGroup-{Guid.NewGuid():N}";
        var blindIndex = BlindIndex.Compute(marker);
        var ids = new List<Guid>();
        for (var i = 0; i < 5; i++)
        {
            var id = await SeedUserAsync();
            await UpdateAsync(id, new UserProfileUpdate(Encryptor.Encrypt(NameField, marker), blindIndex, null));
            ids.Add(id);
        }

        var seen = new List<Guid>();
        KeysetCursor? cursor = null;
        for (var page = 0; page < 10; page++)
        {
            var result = await ListAsync(cursor, limit: 2, fullNameBlindIndex: blindIndex);
            seen.AddRange(result.Items.Select(item => item.Id));
            if (result.NextCursor is null)
            {
                break;
            }

            Assert.True(KeysetCursor.TryDecode(result.NextCursor, out cursor));
        }

        Assert.Equal(5, seen.Count);
        Assert.Equal(5, seen.Distinct().Count());
        Assert.Equal(ids.ToHashSet(), seen.ToHashSet());
    }

    [Fact]
    public async Task List_Summary_IncludesAssignedRoles()
    {
        var name = $"Admin-{Guid.NewGuid():N}";
        var userId = await SeedUserAsync();
        await UpdateAsync(userId, new UserProfileUpdate(Encryptor.Encrypt(NameField, name), BlindIndex.Compute(name), null));
        await AssignRoleAsync(userId, "Admin");

        var page = await ListAsync(cursor: null, limit: 50, fullNameBlindIndex: BlindIndex.Compute(name));

        Assert.Single(page.Items);
        Assert.Contains("Admin", page.Items[0].Roles);
        Assert.Equal(userId, page.Items[0].Id);
    }

    [Fact]
    public async Task ConcurrentUpdates_AtLeastOneSucceeds_FailuresAreConflictNotUnhandled()
    {
        // 對抗式審查 finding（low）：UserManager.UpdateAsync 在樂觀並發衝突時回 ConcurrencyFailure（不拋例外）。
        // 必須映射為 Conflict（409）供重試，而非落到通用 Failure（500）。此測試鎖死該不變式：並發更新同一使用者列時，
        // 至少一筆成功，且任何失敗一律是 Conflict（無論是否真的發生衝突皆成立；8 筆並發極可能觸發至少一次衝突）。
        var userId = await SeedUserAsync();
        _ = Provider; // 先單執行緒建好 DI 容器，避免並發首次存取競爭惰性初始化
        var encryptor = Encryptor;
        var blindIndex = BlindIndex;

        var attempts = await Task.WhenAll(
            Enumerable.Range(0, 8).Select(i =>
                UpdateAsync(userId, new UserProfileUpdate(
                    encryptor.Encrypt(NameField, $"Race-{i}"), blindIndex.Compute($"Race-{i}"), null))));

        Assert.Contains(attempts, attempt => !attempt.IsError);
        Assert.All(
            attempts.Where(attempt => attempt.IsError),
            attempt => Assert.Equal(ErrorType.Conflict, attempt.FirstError.Type));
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
