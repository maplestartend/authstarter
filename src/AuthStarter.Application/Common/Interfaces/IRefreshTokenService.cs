using ErrorOr;

namespace AuthStarter.Application.Common.Interfaces;

/// <summary>
/// 管理 refresh token 的生命週期：簽發、輪替（含重用偵測）與撤銷。原始 token 是高熵不透明值，
/// 資料庫只保存其 SHA-256 雜湊；Application 層只相依於此 port，實作位於 Infrastructure（M6）。
/// access token 的簽發是另一回事，由 <see cref="IJwtTokenService"/> 負責——本服務不發 access token，
/// 輪替成功後回傳對應的 userId，交由呼叫端據此簽發新的 access token。
/// </summary>
public interface IRefreshTokenService
{
    /// <summary>為某位使用者鑄造一枚全新譜系（family）的 refresh token（登入時使用）。</summary>
    Task<RefreshTokenResult> IssueAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>
    /// 驗證並輪替一枚 refresh token（刷新時使用）。有效則撤銷舊列、於同一 family 發出新列，並回傳新 token。
    /// <strong>重用偵測</strong>：若提交的是「已撤銷」的 token（疑似遭竊重放），會撤銷整個 family、強制重新登入，
    /// 並回傳 <see cref="ErrorType.Unauthorized"/>。token 無效或已過期同樣回傳 Unauthorized。
    /// </summary>
    Task<ErrorOr<RefreshRotationResult>> RotateAsync(string rawToken, CancellationToken cancellationToken);

    /// <summary>撤銷單一 refresh token（登出使用）。找不到或已撤銷皆視為成功（冪等）。</summary>
    Task RevokeAsync(string rawToken, CancellationToken cancellationToken);

    /// <summary>撤銷某位使用者目前所有有效的 refresh token（全部登出／安全事件使用）。</summary>
    Task RevokeAllForUserAsync(Guid userId, CancellationToken cancellationToken);
}

/// <summary>新簽發之 refresh token 的結果：原始 token（僅此一次可見）、其譜系與到期時間。</summary>
/// <param name="Token">交付給用戶端的原始不透明 token（base64url）。資料庫只存其雜湊。</param>
/// <param name="Family">輪替譜系識別碼；同一次登入鑄造出的 token 共享一個 family。</param>
/// <param name="ExpiresAt">token 到期的 UTC 時間點。</param>
public sealed record RefreshTokenResult(string Token, Guid Family, DateTimeOffset ExpiresAt);

/// <summary>輪替成功的結果：新的 refresh token 與其所屬使用者（呼叫端據此簽發新的 access token）。</summary>
/// <param name="UserId">此 token 所屬的使用者。</param>
/// <param name="Token">輪替後新發的原始不透明 token（base64url）。</param>
/// <param name="Family">沿用的輪替譜系識別碼。</param>
/// <param name="ExpiresAt">新 token 到期的 UTC 時間點。</param>
public sealed record RefreshRotationResult(Guid UserId, string Token, Guid Family, DateTimeOffset ExpiresAt);
