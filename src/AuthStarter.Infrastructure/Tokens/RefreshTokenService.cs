using System.Buffers.Text;
using System.Security.Cryptography;
using AuthStarter.Application.Common.Interfaces;
using AuthStarter.Domain.Entities;
using ErrorOr;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace AuthStarter.Infrastructure.Tokens;

/// <summary>
/// Refresh token 的生命週期實作。原始 token 為 <see cref="RandomNumberGenerator.GetBytes(int)"/> 產生的
/// 64 位元組高熵不透明值（base64url 交付給用戶端），資料庫只保存其 SHA-256 雜湊。輪替採譜系（family）模型：
/// 有效 token 被輪替時撤銷舊列並於同一 family 發新列；若「已撤銷」的 token 再次出現（重放／竊用），
/// 即撤銷整個 family、強制重新登入。註冊為 Scoped（相依於 scoped 的 <see cref="IAppDbContext"/>）。
/// </summary>
internal sealed class RefreshTokenService(
    IAppDbContext db,
    TimeProvider timeProvider,
    IOptions<JwtOptions> options,
    ILogger<RefreshTokenService> logger) : IRefreshTokenService
{
    private const int TokenSizeBytes = 64;

    private readonly int _refreshTokenDays = options.Value.RefreshTokenDays;

    public async Task<RefreshTokenResult> IssueAsync(Guid userId, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var (rawToken, tokenHash) = GenerateToken();
        var family = Guid.CreateVersion7();
        var expiresAt = now.AddDays(_refreshTokenDays);

        db.RefreshTokens.Add(RefreshToken.Issue(userId, tokenHash, family, expiresAt));
        await db.SaveChangesAsync(cancellationToken);

        return new RefreshTokenResult(rawToken, family, expiresAt);
    }

    public async Task<ErrorOr<RefreshRotationResult>> RotateAsync(string rawToken, CancellationToken cancellationToken)
    {
        if (!TryComputeHash(rawToken, out var presentedHash))
        {
            return Error.Unauthorized("refresh_token.invalid", "Refresh token is invalid.");
        }

        // 不追蹤讀取：輪替的實際寫入改用條件式 UPDATE（見下方），不依賴變更追蹤。
        var token = await db.RefreshTokens.AsNoTracking()
            .FirstOrDefaultAsync(t => t.TokenHash == presentedHash, cancellationToken);

        if (token is null)
        {
            return Error.Unauthorized("refresh_token.invalid", "Refresh token is invalid.");
        }

        var now = timeProvider.GetUtcNow();

        // 重用偵測：提交的是已撤銷的 token（先前輪替或登出時已作廢），視為遭竊重放 → 撤銷整個 family。
        if (token.RevokedAt is not null)
        {
            await RevokeFamilyAsync(token.Family, now, cancellationToken);
            logger.LogWarning(
                "Refresh token reuse detected for user {UserId}, family {Family}; revoked the entire family.",
                token.UserId, token.Family);
            return Error.Unauthorized("refresh_token.reused", "Refresh token has been revoked.");
        }

        if (token.ExpiresAt <= now)
        {
            return Error.Unauthorized("refresh_token.expired", "Refresh token has expired.");
        }

        // 有效 → 輪替。以條件式 UPDATE 原子地「認領」這枚 token：只有 RevokedAt 仍為 null 時才撤銷它，
        // 並一併寫入接替者雜湊（語意等同領域方法 RefreshToken.RotateTo，但在資料庫層一步完成）。
        // 這序列化了並發輪替——同一枚 token 被多個請求同時輪替時，只有一個能認領成功，避免 family
        // 分叉成兩枚同時有效的接替者。
        var (newRawToken, newTokenHash) = GenerateToken();
        var expiresAt = now.AddDays(_refreshTokenDays);

        var claimed = await db.RefreshTokens
            .Where(t => t.TokenHash == presentedHash && t.RevokedAt == null)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(t => t.RevokedAt, now)
                    .SetProperty(t => t.ReplacedByTokenHash, newTokenHash)
                    .SetProperty(t => t.UpdatedAt, now),
                cancellationToken);

        if (claimed == 0)
        {
            // 在我們讀取後、認領前，已有另一個並發請求搶先輪替/撤銷了它（例如 SPA 重複送出）。
            // 視為良性的並發衝突回 409，而<em>不</em>撤整個 family（以免誤殺常見的重複提交）；
            // 真正的竊用偵測仍由上方「已撤銷 token 再次出現 → 撤整個 family」那條路徑負責。
            logger.LogInformation(
                "Concurrent refresh-token rotation conflict for user {UserId}, family {Family}.",
                token.UserId, token.Family);
            return Error.Conflict("refresh_token.conflict", "Refresh token was already rotated by a concurrent request.");
        }

        // 已成功認領 parent，才發出接替者。若此處失敗，結果是「舊列已撤銷但無接替者」——
        // fail-safe（使用者需重新登入），而非分叉或可被重放。
        db.RefreshTokens.Add(RefreshToken.Issue(token.UserId, newTokenHash, token.Family, expiresAt));
        await db.SaveChangesAsync(cancellationToken);

        return new RefreshRotationResult(token.UserId, newRawToken, token.Family, expiresAt);
    }

    public async Task RevokeAsync(string rawToken, CancellationToken cancellationToken)
    {
        if (!TryComputeHash(rawToken, out var presentedHash))
        {
            return; // 無效輸入：沒有對應的列可撤銷（冪等）。
        }

        var now = timeProvider.GetUtcNow();
        // bulk 更新，無需載入實體；手動更新 UpdatedAt，因為 ExecuteUpdate 不會觸發稽核 interceptor。
        await db.RefreshTokens
            .Where(t => t.TokenHash == presentedHash && t.RevokedAt == null)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(t => t.RevokedAt, now)
                    .SetProperty(t => t.UpdatedAt, now),
                cancellationToken);
    }

    public async Task RevokeAllForUserAsync(Guid userId, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        await db.RefreshTokens
            .Where(t => t.UserId == userId && t.RevokedAt == null)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(t => t.RevokedAt, now)
                    .SetProperty(t => t.UpdatedAt, now),
                cancellationToken);
    }

    private Task RevokeFamilyAsync(Guid family, DateTimeOffset now, CancellationToken cancellationToken) =>
        db.RefreshTokens
            .Where(t => t.Family == family && t.RevokedAt == null)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(t => t.RevokedAt, now)
                    .SetProperty(t => t.UpdatedAt, now),
                cancellationToken);

    private static (string RawToken, byte[] TokenHash) GenerateToken()
    {
        var raw = RandomNumberGenerator.GetBytes(TokenSizeBytes);
        return (Base64Url.EncodeToString(raw), SHA256.HashData(raw));
    }

    /// <summary>把用戶端提交的 base64url token 解碼後計算 SHA-256；非法格式或長度即視為無效（不擲例外）。</summary>
    private static bool TryComputeHash(string rawToken, out byte[] hash)
    {
        hash = [];
        if (string.IsNullOrEmpty(rawToken))
        {
            return false;
        }

        byte[] bytes;
        try
        {
            bytes = Base64Url.DecodeFromChars(rawToken);
        }
        catch (FormatException)
        {
            return false;
        }

        if (bytes.Length != TokenSizeBytes)
        {
            return false;
        }

        hash = SHA256.HashData(bytes);
        return true;
    }
}
