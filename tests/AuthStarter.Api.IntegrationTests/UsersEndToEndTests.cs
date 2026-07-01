using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using AuthStarter.Infrastructure.Identity;
using AuthStarter.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AuthStarter.Api.IntegrationTests;

/// <summary>
/// Users 個人資料（M9b）端到端整合測試：完整 HTTP pipeline + Testcontainers Postgres。涵蓋面試核心——
/// (1) <strong>PII 欄位級 AES-GCM 加密</strong>：PUT 寫入 → 直接查 DB 的 <c>FullName</c> bytea 確認為密文 → GET 讀回明文；
/// (2) <strong>完整取代</strong>：省略欄位即清空；(3) <strong>AdminOnly 授權</strong>：一般使用者列清單回 403、管理員 200、
/// 可分頁與以姓名（blind index）搜尋；(4) 未驗證回 401；(5) 驗證（未來出生日期）回 400。
/// </summary>
public sealed class UsersEndToEndTests(UsersWebAppFactory factory, PostgresContainerFixture db)
    : IClassFixture<UsersWebAppFactory>, IAsyncLifetime
{
    /// <summary>每個測試前以 Respawn 清空共用容器的資料，確保測試彼此隔離。</summary>
    public ValueTask InitializeAsync() => db.ResetAsync(TestContext.Current.CancellationToken);

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private const string Password = "Correct-Horse-9-Battery";

    private static string UniqueEmail() => $"users-e2e-{Guid.NewGuid():N}@example.com";

    // 直接以 UserManager 植入「已確認信箱」的使用者（可選賦予角色），避開信箱確認流程。
    private async Task<string> SeedConfirmedUserAsync(string? role = null)
    {
        var email = UniqueEmail();
        using var scope = factory.Services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var result = await userManager.CreateAsync(
            new AppUser { UserName = email, Email = email, EmailConfirmed = true }, Password);
        Assert.True(result.Succeeded);

        if (role is not null)
        {
            var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<AppRole>>();
            if (!await roleManager.RoleExistsAsync(role))
            {
                await roleManager.CreateAsync(new AppRole { Name = role });
            }

            var user = await userManager.FindByEmailAsync(email);
            await userManager.AddToRoleAsync(user!, role);
        }

        return email;
    }

    private async Task<HttpClient> AuthenticatedClientAsync(string email)
    {
        var client = factory.CreateClient();
        var response = await client.PostAsJsonAsync(
            "/api/v1/auth/login", new { Email = email, Password }, TestContext.Current.CancellationToken);
        response.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(
            await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        var accessToken = doc.RootElement.GetProperty("tokens").GetProperty("accessToken").GetString()!;
        client.DefaultRequestHeaders.Authorization = new("Bearer", accessToken);
        return client;
    }

    [Fact]
    public async Task Owner_can_update_and_read_back_decrypted_profile()
    {
        var client = await AuthenticatedClientAsync(await SeedConfirmedUserAsync());

        var put = await client.PutAsJsonAsync(
            "/api/v1/users/me",
            new { fullName = "Ada Lovelace", dateOfBirth = "1985-07-15" },
            TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NoContent, put.StatusCode);

        var get = await client.GetAsync(new Uri("/api/v1/users/me", UriKind.Relative), TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, get.StatusCode);
        using var doc = JsonDocument.Parse(await get.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Equal("Ada Lovelace", doc.RootElement.GetProperty("fullName").GetString());
        Assert.Equal("1985-07-15", doc.RootElement.GetProperty("dateOfBirth").GetString());
    }

    [Fact]
    public async Task Profile_pii_is_stored_encrypted_not_as_plaintext()
    {
        const string secretName = "Plaintext-Should-Never-Touch-Disk";
        var email = await SeedConfirmedUserAsync();
        var client = await AuthenticatedClientAsync(email);

        var put = await client.PutAsJsonAsync(
            "/api/v1/users/me", new { fullName = secretName }, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NoContent, put.StatusCode);

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var user = await db.Users.AsNoTracking()
            .FirstAsync(u => u.Email == email, TestContext.Current.CancellationToken);

        var cipher = user.FullName!.ToCipher();
        Assert.DoesNotContain(
            Convert.ToHexString(Encoding.UTF8.GetBytes(secretName)),
            Convert.ToHexString(cipher),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task Update_with_omitted_fields_clears_profile()
    {
        var client = await AuthenticatedClientAsync(await SeedConfirmedUserAsync());

        await client.PutAsJsonAsync(
            "/api/v1/users/me",
            new { fullName = "Temporary Name", dateOfBirth = "2000-01-01" },
            TestContext.Current.CancellationToken);

        // 完整取代：空 body 清空所有 PII。
        var clear = await client.PutAsJsonAsync(
            "/api/v1/users/me", new { }, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NoContent, clear.StatusCode);

        var get = await client.GetAsync(new Uri("/api/v1/users/me", UriKind.Relative), TestContext.Current.CancellationToken);
        using var doc = JsonDocument.Parse(await get.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Equal(JsonValueKind.Null, doc.RootElement.GetProperty("fullName").ValueKind);
        Assert.Equal(JsonValueKind.Null, doc.RootElement.GetProperty("dateOfBirth").ValueKind);
    }

    [Fact]
    public async Task Unauthenticated_profile_request_is_rejected()
    {
        var client = factory.CreateClient();
        var response = await client.GetAsync(new Uri("/api/v1/users/me", UriKind.Relative), TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Future_date_of_birth_is_rejected_with_400()
    {
        var client = await AuthenticatedClientAsync(await SeedConfirmedUserAsync());
        var future = DateOnly.FromDateTime(DateTime.UtcNow).AddYears(1).ToString("O");

        var put = await client.PutAsJsonAsync(
            "/api/v1/users/me", new { dateOfBirth = future }, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, put.StatusCode);
    }

    [Fact]
    public async Task NonAdmin_listing_users_is_forbidden()
    {
        var client = await AuthenticatedClientAsync(await SeedConfirmedUserAsync());

        var response = await client.GetAsync(new Uri("/api/v1/users", UriKind.Relative), TestContext.Current.CancellationToken);

        // 已驗證但缺 Admin 角色 → 403（非 401）。
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Admin_can_list_users_with_keyset_pagination()
    {
        // 先建幾個一般使用者，確保清單至少有數筆。
        for (var i = 0; i < 3; i++)
        {
            await SeedConfirmedUserAsync();
        }

        var adminClient = await AuthenticatedClientAsync(await SeedConfirmedUserAsync("Admin"));

        var firstPage = await adminClient.GetAsync(
            new Uri("/api/v1/users?limit=2", UriKind.Relative), TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, firstPage.StatusCode);
        using var doc = JsonDocument.Parse(await firstPage.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Equal(2, doc.RootElement.GetProperty("items").GetArrayLength());
        var nextCursor = doc.RootElement.GetProperty("nextCursor").GetString();
        Assert.False(string.IsNullOrEmpty(nextCursor)); // 還有更多（總數 > 2）

        // 摘要不應外洩 PII 欄位（fullName/dateOfBirth 不在 UserSummary 形狀內）。
        var first = doc.RootElement.GetProperty("items")[0];
        Assert.False(first.TryGetProperty("fullName", out _));
        Assert.False(first.TryGetProperty("dateOfBirth", out _));
        Assert.True(first.TryGetProperty("email", out _));

        var secondPage = await adminClient.GetAsync(
            new Uri($"/api/v1/users?limit=2&cursor={Uri.EscapeDataString(nextCursor!)}", UriKind.Relative),
            TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, secondPage.StatusCode);
    }

    [Fact]
    public async Task Admin_can_search_users_by_full_name_via_blind_index()
    {
        // 目標使用者以唯一姓名設定個人資料。
        var targetName = $"Grace Hopper {Guid.NewGuid():N}";
        var targetClient = await AuthenticatedClientAsync(await SeedConfirmedUserAsync());
        await targetClient.PutAsJsonAsync(
            "/api/v1/users/me", new { fullName = targetName }, TestContext.Current.CancellationToken);

        var adminClient = await AuthenticatedClientAsync(await SeedConfirmedUserAsync("Admin"));

        var response = await adminClient.GetAsync(
            new Uri($"/api/v1/users?fullName={Uri.EscapeDataString(targetName)}", UriKind.Relative),
            TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));

        // blind index 精確比對：恰好命中目標使用者一筆。
        Assert.Equal(1, doc.RootElement.GetProperty("items").GetArrayLength());
    }

    [Fact]
    public async Task Admin_listing_with_malformed_cursor_returns_400()
    {
        var adminClient = await AuthenticatedClientAsync(await SeedConfirmedUserAsync("Admin"));

        var response = await adminClient.GetAsync(
            new Uri("/api/v1/users?cursor=not-a-valid-cursor", UriKind.Relative), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
}
