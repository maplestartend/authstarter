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
/// SecureNotes（M9a）端到端整合測試：完整 HTTP pipeline + Testcontainers Postgres。涵蓋核心情境——
/// (1) <strong>resource-based 授權</strong>：擁有者可讀、非擁有者回 404（不洩漏存在性）、未驗證回 401；
/// (2) <strong>欄位級 AES-GCM 加密落地</strong>：直接查 DB 的 <c>content</c> bytea 確認為密文（不含明文）；
/// (3) <strong>keyset 分頁</strong>：游標翻頁不重不漏。
/// </summary>
public sealed class SecureNotesEndToEndTests(SecureNotesWebAppFactory factory, PostgresContainerFixture db)
    : IClassFixture<SecureNotesWebAppFactory>, IAsyncLifetime
{
    /// <summary>每個測試前以 Respawn 清空共用容器的資料，確保測試彼此隔離。</summary>
    public ValueTask InitializeAsync() => db.ResetAsync(TestContext.Current.CancellationToken);

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private const string Password = "Correct-Horse-9-Battery";
    private static readonly string[] Tags = ["e2e"];

    private static string UniqueEmail() => $"notes-e2e-{Guid.NewGuid():N}@example.com";

    // 直接以 UserManager 植入「已確認信箱」的使用者（避開信箱確認流程）。
    private async Task<string> SeedConfirmedUserAsync()
    {
        var email = UniqueEmail();
        using var scope = factory.Services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var result = await userManager.CreateAsync(
            new AppUser { UserName = email, Email = email, EmailConfirmed = true }, Password);
        Assert.True(result.Succeeded);
        return email;
    }

    // 登入取得 bearer client（已掛上 access token）。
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

    private static async Task<Guid> CreateNoteAsync(HttpClient client, string title, string content)
    {
        var response = await client.PostAsJsonAsync(
            "/api/v1/notes",
            new { Title = title, Content = content, Category = "Personal", Tags },
            TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        using var doc = JsonDocument.Parse(
            await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        return doc.RootElement.GetProperty("id").GetGuid();
    }

    [Fact]
    public async Task Owner_can_create_and_read_back_decrypted_note()
    {
        var client = await AuthenticatedClientAsync(await SeedConfirmedUserAsync());
        const string secret = "my-very-secret-note-body";

        var noteId = await CreateNoteAsync(client, "Title A", secret);

        var get = await client.GetAsync(new Uri($"/api/v1/notes/{noteId}", UriKind.Relative), TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, get.StatusCode);
        using var doc = JsonDocument.Parse(await get.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Equal(secret, doc.RootElement.GetProperty("content").GetString()); // 讀回已解密
        Assert.Equal("Title A", doc.RootElement.GetProperty("title").GetString());
    }

    [Fact]
    public async Task NonOwner_gets_404_for_another_users_note()
    {
        var ownerClient = await AuthenticatedClientAsync(await SeedConfirmedUserAsync());
        var noteId = await CreateNoteAsync(ownerClient, "Owner's note", "owner secret");

        var otherClient = await AuthenticatedClientAsync(await SeedConfirmedUserAsync());
        var get = await otherClient.GetAsync(new Uri($"/api/v1/notes/{noteId}", UriKind.Relative), TestContext.Current.CancellationToken);

        // resource-based 授權：非擁有者回 404（不洩漏存在性），而非 403。
        Assert.Equal(HttpStatusCode.NotFound, get.StatusCode);
    }

    [Fact]
    public async Task Unauthenticated_request_is_rejected()
    {
        var client = factory.CreateClient();

        var response = await client.GetAsync(new Uri($"/api/v1/notes/{Guid.NewGuid()}", UriKind.Relative), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Note_content_is_stored_encrypted_not_as_plaintext()
    {
        var client = await AuthenticatedClientAsync(await SeedConfirmedUserAsync());
        const string secret = "plaintext-should-never-touch-disk";

        var noteId = await CreateNoteAsync(client, "Encrypted", secret);

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var note = await db.SecureNotes.AsNoTracking()
            .FirstAsync(n => n.Id == noteId, TestContext.Current.CancellationToken);

        var cipher = note.Content.ToCipher();
        var plaintextBytes = Encoding.UTF8.GetBytes(secret);
        Assert.DoesNotContain(Convert.ToHexString(plaintextBytes), Convert.ToHexString(cipher), StringComparison.Ordinal);
    }

    [Fact]
    public async Task List_returns_only_callers_notes_and_pages_with_cursor()
    {
        var client = await AuthenticatedClientAsync(await SeedConfirmedUserAsync());
        for (var i = 0; i < 3; i++)
        {
            await CreateNoteAsync(client, $"Note {i}", $"body {i}");
        }

        // 另一使用者的筆記不應出現在本人的清單。
        var otherClient = await AuthenticatedClientAsync(await SeedConfirmedUserAsync());
        await CreateNoteAsync(otherClient, "Other note", "other body");

        // 第一頁（limit=2）→ 應有 2 筆 + nextCursor。
        var firstPage = await client.GetAsync(new Uri("/api/v1/notes?limit=2", UriKind.Relative), TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, firstPage.StatusCode);
        using var firstDoc = JsonDocument.Parse(await firstPage.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Equal(2, firstDoc.RootElement.GetProperty("items").GetArrayLength());
        var nextCursor = firstDoc.RootElement.GetProperty("nextCursor").GetString();
        Assert.False(string.IsNullOrEmpty(nextCursor));

        // 第二頁（帶游標）→ 剩 1 筆、無下一頁。
        var secondPage = await client.GetAsync(
            new Uri($"/api/v1/notes?limit=2&cursor={Uri.EscapeDataString(nextCursor!)}", UriKind.Relative),
            TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, secondPage.StatusCode);
        using var secondDoc = JsonDocument.Parse(await secondPage.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Equal(1, secondDoc.RootElement.GetProperty("items").GetArrayLength());
        Assert.Null(secondDoc.RootElement.GetProperty("nextCursor").GetString());
    }

    [Fact]
    public async Task List_with_malformed_cursor_returns_400()
    {
        var client = await AuthenticatedClientAsync(await SeedConfirmedUserAsync());

        var response = await client.GetAsync(
            new Uri("/api/v1/notes?cursor=not-a-valid-cursor", UriKind.Relative), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task List_pages_correctly_when_notes_share_the_same_CreatedAt()
    {
        // 鎖死 keyset 全序中最易出錯的分支：當多筆 CreatedAt 完全相同時，靠 Id 決勝、跨頁不重不漏。
        var client = await AuthenticatedClientAsync(await SeedConfirmedUserAsync());
        var ids = new List<Guid>();
        for (var i = 0; i < 5; i++)
        {
            ids.Add(await CreateNoteAsync(client, $"Same-time {i}", $"body {i}"));
        }

        // 把這 5 筆的 CreatedAt 釘成同一值，強制查詢走 (CreatedAt 相同 → Id < cursor.Id) 的決勝分支。
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var fixedAt = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
            await db.SecureNotes
                .Where(note => ids.Contains(note.Id))
                .ExecuteUpdateAsync(
                    setters => setters.SetProperty(note => note.CreatedAt, fixedAt),
                    TestContext.Current.CancellationToken);
        }

        // 以 limit=2 翻完所有頁，蒐集跨頁 id。
        var seen = new List<Guid>();
        string? cursor = null;
        for (var page = 0; page < 10; page++)
        {
            var url = cursor is null
                ? "/api/v1/notes?limit=2"
                : $"/api/v1/notes?limit=2&cursor={Uri.EscapeDataString(cursor)}";
            var response = await client.GetAsync(new Uri(url, UriKind.Relative), TestContext.Current.CancellationToken);
            response.EnsureSuccessStatusCode();
            using var doc = JsonDocument.Parse(
                await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
            foreach (var item in doc.RootElement.GetProperty("items").EnumerateArray())
            {
                seen.Add(item.GetProperty("id").GetGuid());
            }

            cursor = doc.RootElement.GetProperty("nextCursor").GetString();
            if (cursor is null)
            {
                break;
            }
        }

        Assert.Equal(5, seen.Count);                              // 不遺漏
        Assert.Equal(5, seen.Distinct().Count());                // 不重複
        Assert.Equal(ids.ToHashSet(), seen.ToHashSet());         // 正好是這 5 筆
    }
}
