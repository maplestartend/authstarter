using AuthStarter.Domain.Entities;

namespace AuthStarter.Domain.UnitTests.Entities;

public sealed class RefreshTokenTests
{
    private static readonly DateTimeOffset Now = new(2026, 6, 29, 12, 0, 0, TimeSpan.Zero);

    private static RefreshToken Issue(DateTimeOffset? expiresAt = null) =>
        RefreshToken.Issue(
            userId: Guid.CreateVersion7(),
            tokenHash: [1, 2, 3],
            family: Guid.CreateVersion7(),
            expiresAt: expiresAt ?? Now.AddDays(7));

    [Fact]
    public void Issue_starts_active_and_unrevoked()
    {
        var token = Issue();

        Assert.NotEqual(Guid.Empty, token.Id);
        Assert.Null(token.RevokedAt);
        Assert.Null(token.ReplacedByTokenHash);
        Assert.True(token.IsActive(Now));
    }

    [Fact]
    public void IsActive_is_false_once_expired()
    {
        var token = Issue(expiresAt: Now.AddMinutes(-1));

        Assert.False(token.IsActive(Now));
    }

    [Fact]
    public void IsActive_is_false_once_revoked()
    {
        var token = Issue();
        token.Revoke(Now);

        Assert.False(token.IsActive(Now));
    }

    [Fact]
    public void Revoke_sets_the_revocation_time()
    {
        var token = Issue();

        token.Revoke(Now);

        Assert.Equal(Now, token.RevokedAt);
    }

    [Fact]
    public void Revoke_is_idempotent_and_keeps_the_first_revocation_time()
    {
        var token = Issue();

        token.Revoke(Now);
        token.Revoke(Now.AddHours(1));

        Assert.Equal(Now, token.RevokedAt);
    }

    [Fact]
    public void RotateTo_revokes_and_links_the_successor()
    {
        var token = Issue();
        byte[] successor = [9, 9, 9];

        token.RotateTo(successor, Now);

        Assert.Equal(Now, token.RevokedAt);
        Assert.Equal(successor, token.ReplacedByTokenHash);
        Assert.False(token.IsActive(Now));
    }

    [Fact]
    public void RotateTo_does_not_overwrite_an_existing_successor()
    {
        var token = Issue();
        byte[] first = [1];
        byte[] second = [2];

        token.RotateTo(first, Now);
        token.RotateTo(second, Now.AddHours(1));

        Assert.Equal(first, token.ReplacedByTokenHash);
        Assert.Equal(Now, token.RevokedAt);
    }

    [Fact]
    public void RotateTo_rejects_a_null_successor_hash()
    {
        var token = Issue();

        Assert.Throws<ArgumentNullException>(() => token.RotateTo(null!, Now));
    }
}
