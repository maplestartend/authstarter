using AuthStarter.Domain.Common;

namespace AuthStarter.Domain.Entities;

/// <summary>
/// 一筆已持久化的 refresh token。原始 token 從不儲存——只儲存交付給用戶端的高熵不透明值的
/// SHA-256 雜湊。輪替（M6）會撤銷舊的列並將其連結至接替它的列；當偵測到 token 重用時，
/// 會一次撤銷整個 <see cref="Family"/>。
/// </summary>
public sealed class RefreshToken : IAuditable
{
    // EF 具體化建構子。
    private RefreshToken()
    {
    }

    public Guid Id { get; private set; }

    /// <summary>token 的擁有者（指向 Identity 使用者的 FK）。</summary>
    public Guid UserId { get; private set; }

    /// <summary>不透明 token 的 SHA-256 雜湊（32 位元組）。原始 token 從不持久化。</summary>
    public byte[] TokenHash { get; private set; } = [];

    /// <summary>輪替譜系：源自同一次登入鑄造出的所有 token 共享一個 family；重用會撤銷整個 family。</summary>
    public Guid Family { get; private set; }

    public DateTimeOffset ExpiresAt { get; private set; }

    public DateTimeOffset? RevokedAt { get; private set; }

    /// <summary>在輪替時接替此 token 的那個 token 的 SHA-256 雜湊（在輪替前為 null）。</summary>
    public byte[]? ReplacedByTokenHash { get; private set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    /// <summary>簽發一筆新的 token 列。</summary>
    public static RefreshToken Issue(Guid userId, byte[] tokenHash, Guid family, DateTimeOffset expiresAt) =>
        new()
        {
            Id = Guid.CreateVersion7(),
            UserId = userId,
            TokenHash = tokenHash,
            Family = family,
            ExpiresAt = expiresAt,
        };

    /// <summary>此 token 是否仍可使用：尚未撤銷且尚未過期。</summary>
    public bool IsActive(DateTimeOffset now) => RevokedAt is null && ExpiresAt > now;

    /// <summary>撤銷此 token。冪等：已撤銷者不會更動其撤銷時間。</summary>
    public void Revoke(DateTimeOffset now) => RevokedAt ??= now;

    /// <summary>
    /// 在輪替時把此 token 換成接替它的新 token：撤銷自己，並記下接替者的雜湊（建立譜系鏈）。
    /// 接替者的雜湊一旦設定即不再變動，使輪替鏈可被稽核。
    /// </summary>
    public void RotateTo(byte[] replacementTokenHash, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(replacementTokenHash);
        Revoke(now);
        ReplacedByTokenHash ??= replacementTokenHash;
    }
}
