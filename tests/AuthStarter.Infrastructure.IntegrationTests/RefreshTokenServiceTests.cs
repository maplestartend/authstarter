using System.Buffers.Text;
using System.Security.Cryptography;
using AuthStarter.Application.Common.Interfaces;
using AuthStarter.Domain.Entities;
using AuthStarter.Infrastructure.Identity;
using AuthStarter.Infrastructure.Persistence;
using AuthStarter.Infrastructure.Tokens;
using ErrorOr;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace AuthStarter.Infrastructure.IntegrationTests;

/// <summary>
/// RefreshTokenService 對真實 PostgreSQL 的整合測試，聚焦面試核心亮點：高熵不透明 token（只存雜湊）、
/// 輪替（rotation），以及重用偵測（reuse detection）——重放已撤銷的 token 會撤銷整個 family。
/// <para>
/// 每個 service 操作都各自開一個 <see cref="AppDbContext"/>，刻意模擬正式環境「每個 HTTP 請求一個 scoped
/// context」的邊界——避免在同一個 change tracker 內，因 ExecuteUpdate（繞過追蹤）而讀到過時的已追蹤實例。
/// </para>
/// </summary>
public sealed class RefreshTokenServiceTests(PostgresFixture fixture) : IAsyncLifetime
{
    private static readonly DateTimeOffset Start = new(2026, 6, 29, 12, 0, 0, TimeSpan.Zero);

    /// <summary>每個測試前以 Respawn 清空共用容器的資料，確保測試彼此隔離（xUnit 每個測試方法各建一個類別實例）。</summary>
    public ValueTask InitializeAsync() => fixture.ResetAsync(TestContext.Current.CancellationToken);

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private static byte[] HashOf(string rawToken) => SHA256.HashData(Base64Url.DecodeFromChars(rawToken));

    // ── 每個 op 一個 context（模擬 per-request scope）───────────────────────────
    private async Task<RefreshTokenResult> IssueAsync(TimeProvider clock, Guid userId, CancellationToken ct)
    {
        await using var db = fixture.CreateContext(clock);
        return await Service(db, clock).IssueAsync(userId, ct);
    }

    private async Task<ErrorOr<RefreshRotationResult>> RotateAsync(TimeProvider clock, string rawToken, CancellationToken ct)
    {
        await using var db = fixture.CreateContext(clock);
        return await Service(db, clock).RotateAsync(rawToken, ct);
    }

    private async Task RevokeAsync(TimeProvider clock, string rawToken, CancellationToken ct)
    {
        await using var db = fixture.CreateContext(clock);
        await Service(db, clock).RevokeAsync(rawToken, ct);
    }

    private async Task RevokeAllForUserAsync(TimeProvider clock, Guid userId, CancellationToken ct)
    {
        await using var db = fixture.CreateContext(clock);
        await Service(db, clock).RevokeAllForUserAsync(userId, ct);
    }

    private static RefreshTokenService Service(AppDbContext db, TimeProvider clock) =>
        new(db, clock, Options.Create(new JwtOptions { RefreshTokenDays = 7 }), NullLogger<RefreshTokenService>.Instance);

    private async Task<Guid> SeedUserAsync(TimeProvider clock, CancellationToken ct)
    {
        await using var db = fixture.CreateContext(clock);
        var unique = Guid.NewGuid().ToString("N");
        var user = new AppUser
        {
            UserName = unique,
            NormalizedUserName = unique.ToUpperInvariant(),
            Email = $"{unique}@test.local",
            NormalizedEmail = $"{unique}@test.local".ToUpperInvariant(),
        };
        db.Users.Add(user);
        await db.SaveChangesAsync(ct);
        return user.Id;
    }

    [Fact]
    public async Task IssueAsync_persists_only_the_hash_of_a_64_byte_token()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new TestClock(Start);
        var userId = await SeedUserAsync(clock, ct);

        var result = await IssueAsync(clock, userId, ct);

        var rawBytes = Base64Url.DecodeFromChars(result.Token);
        Assert.Equal(64, rawBytes.Length);
        Assert.Equal(clock.UtcNow.AddDays(7), result.ExpiresAt);

        await using var verify = fixture.CreateContext(clock);
        var row = await verify.RefreshTokens.AsNoTracking().SingleAsync(t => t.UserId == userId, ct);
        Assert.Equal(SHA256.HashData(rawBytes), row.TokenHash);
        Assert.Equal(result.Family, row.Family);
        Assert.Null(row.RevokedAt);
        Assert.True(row.IsActive(clock.UtcNow));
    }

    [Fact]
    public async Task RotateAsync_revokes_the_old_token_and_issues_a_successor_in_the_same_family()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new TestClock(Start);
        var userId = await SeedUserAsync(clock, ct);

        var first = await IssueAsync(clock, userId, ct);
        var rotated = await RotateAsync(clock, first.Token, ct);

        Assert.False(rotated.IsError);
        Assert.Equal(userId, rotated.Value.UserId);
        Assert.NotEqual(first.Token, rotated.Value.Token);
        Assert.Equal(first.Family, rotated.Value.Family);

        await using var verify = fixture.CreateContext(clock);
        var rows = await verify.RefreshTokens.AsNoTracking()
            .Where(t => t.Family == first.Family).ToListAsync(ct);
        Assert.Equal(2, rows.Count);

        var old = rows.Single(r => r.TokenHash.SequenceEqual(HashOf(first.Token)));
        var successor = rows.Single(r => r.TokenHash.SequenceEqual(HashOf(rotated.Value.Token)));
        Assert.NotNull(old.RevokedAt);
        Assert.Equal(successor.TokenHash, old.ReplacedByTokenHash);
        Assert.Null(successor.RevokedAt);
    }

    [Fact]
    public async Task RotateAsync_reusing_a_revoked_token_revokes_the_entire_family()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new TestClock(Start);
        var userId = await SeedUserAsync(clock, ct);

        var first = await IssueAsync(clock, userId, ct);
        var rotated = await RotateAsync(clock, first.Token, ct); // first 變成已撤銷
        Assert.False(rotated.IsError);

        // 重放已撤銷的 first → 視為竊用。
        var reuse = await RotateAsync(clock, first.Token, ct);

        Assert.True(reuse.IsError);
        Assert.Equal("refresh_token.reused", reuse.FirstError.Code);
        Assert.Equal(ErrorType.Unauthorized, reuse.FirstError.Type);

        // 整個 family 都被撤銷——包含剛輪替出來、原本有效的接替者。
        await using var verify = fixture.CreateContext(clock);
        var active = await verify.RefreshTokens.AsNoTracking()
            .CountAsync(t => t.Family == first.Family && t.RevokedAt == null, ct);
        Assert.Equal(0, active);
    }

    [Fact]
    public async Task RotateAsync_rejects_an_unknown_or_malformed_token()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new TestClock(Start);

        var malformed = await RotateAsync(clock, "!!!not-base64url!!!", ct);
        Assert.True(malformed.IsError);
        Assert.Equal("refresh_token.invalid", malformed.FirstError.Code);

        // 格式合法、長度正確，但 DB 裡沒有對應雜湊。
        var absent = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(64));
        var notFound = await RotateAsync(clock, absent, ct);
        Assert.True(notFound.IsError);
        Assert.Equal("refresh_token.invalid", notFound.FirstError.Code);
    }

    [Fact]
    public async Task RotateAsync_rejects_an_expired_token()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new TestClock(Start);
        var userId = await SeedUserAsync(clock, ct);

        var first = await IssueAsync(clock, userId, ct);
        clock.UtcNow = Start.AddDays(8); // 超過 7 天到期

        var expired = await RotateAsync(clock, first.Token, ct);

        Assert.True(expired.IsError);
        Assert.Equal("refresh_token.expired", expired.FirstError.Code);
    }

    [Fact]
    public async Task RevokeAsync_revokes_a_single_token_and_later_reuse_trips_detection()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new TestClock(Start);
        var userId = await SeedUserAsync(clock, ct);

        var token = await IssueAsync(clock, userId, ct);
        await RevokeAsync(clock, token.Token, ct);

        await using var verify = fixture.CreateContext(clock);
        var row = await verify.RefreshTokens.AsNoTracking().SingleAsync(t => t.UserId == userId, ct);
        Assert.NotNull(row.RevokedAt);

        // 登出後若有人再拿該 token 來刷新 → 命中重用偵測。
        var reuse = await RotateAsync(clock, token.Token, ct);
        Assert.True(reuse.IsError);
        Assert.Equal("refresh_token.reused", reuse.FirstError.Code);
    }

    [Fact]
    public async Task RevokeAllForUserAsync_revokes_every_active_token_for_the_user()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new TestClock(Start);
        var userId = await SeedUserAsync(clock, ct);

        await IssueAsync(clock, userId, ct);
        await IssueAsync(clock, userId, ct);

        await RevokeAllForUserAsync(clock, userId, ct);

        await using var verify = fixture.CreateContext(clock);
        var active = await verify.RefreshTokens.AsNoTracking()
            .CountAsync(t => t.UserId == userId && t.RevokedAt == null, ct);
        Assert.Equal(0, active);
    }

    [Fact]
    public async Task Concurrent_rotation_of_the_same_token_never_forks_the_family()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new TestClock(Start);
        var userId = await SeedUserAsync(clock, ct);

        var first = await IssueAsync(clock, userId, ct);

        // 兩個請求（各自獨立 context，模擬兩個並發 HTTP 請求）幾乎同時輪替同一枚有效 token。
        var results = await Task.WhenAll(
            RotateAsync(clock, first.Token, ct),
            RotateAsync(clock, first.Token, ct));

        // 核心不變量：絕不會兩個都成功——恰好一個成功，另一個被擋下（樂觀並發衝突，或先後順序下命中重用偵測）。
        Assert.Equal(1, results.Count(r => !r.IsError));
        var failed = results.Single(r => r.IsError);
        Assert.True(
            failed.FirstError.Code is "refresh_token.conflict" or "refresh_token.reused",
            $"unexpected error code: {failed.FirstError.Code}");

        // family 絕不分叉成兩枚同時有效的接替者（修正前此值會是 2）。
        await using var verify = fixture.CreateContext(clock);
        var active = await verify.RefreshTokens.AsNoTracking()
            .CountAsync(t => t.Family == first.Family && t.RevokedAt == null, ct);
        Assert.True(active <= 1, $"family forked into {active} active successors");
    }

    [Fact]
    public async Task RemoveExpiredAsync_deletes_only_expired_rows()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new TestClock(Start);
        var userId = await SeedUserAsync(clock, ct);

        var valid = await IssueAsync(clock, userId, ct);

        var expiredHash = SHA256.HashData(RandomNumberGenerator.GetBytes(64));
        await using (var seed = fixture.CreateContext(clock))
        {
            seed.RefreshTokens.Add(RefreshToken.Issue(userId, expiredHash, Guid.CreateVersion7(), Start.AddDays(-1)));
            await seed.SaveChangesAsync(ct);
        }

        await using var cleanupCtx = fixture.CreateContext(clock);
        var removed = await ExpiredRefreshTokenCleanupService.RemoveExpiredAsync(cleanupCtx, clock.UtcNow, ct);
        Assert.Equal(1, removed);

        await using var verify = fixture.CreateContext(clock);
        Assert.True(await verify.RefreshTokens.AsNoTracking().AnyAsync(t => t.TokenHash == HashOf(valid.Token), ct));
        Assert.False(await verify.RefreshTokens.AsNoTracking().AnyAsync(t => t.TokenHash == expiredHash, ct));
    }
}
