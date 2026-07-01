using ErrorOr;

namespace AuthStarter.Application.Common.Interfaces;

/// <summary>
/// Passkey/WebAuthn 的 port：包住 .NET 10 ASP.NET Core Identity 內建的 passkey 支援
/// （<c>SignInManager</c> 的 attestation/assertion 與 <c>UserManager</c> 的 passkey 儲存），讓
/// <c>Microsoft.AspNetCore.Identity</c> 不滲入 Application。註冊為 Scoped。
/// <para>
/// <strong>JWT 取向</strong>：登入只用低階 assertion <em>驗證</em>身分（不種 Identity 登入 cookie），由呼叫端據此
/// 自簽我們既有的 JWT + refresh token。WebAuthn 的 challenge 狀態由底層存在短命的 Identity cookie，因此 begin/complete
/// 必須在同一個瀏覽器工作階段（cookie 來回）內完成——passkey 本質上是瀏覽器流程。
/// </para>
/// </summary>
public interface IPasskeyService
{
    /// <summary>
    /// 【已登入】開始註冊 passkey：產生 WebAuthn creation options（JSON，供前端 <c>navigator.credentials.create</c>）。
    /// 找不到使用者回 <see cref="ErrorType.NotFound"/>。底層會把 challenge 暫存於 cookie。
    /// </summary>
    Task<ErrorOr<string>> CreateRegistrationOptionsAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>
    /// 【已登入】完成註冊 passkey：驗證瀏覽器回傳的 attestation credential JSON，通過後存入該使用者
    /// （可選地命名）。credential 無效回 <see cref="ErrorType.Validation"/>。
    /// </summary>
    Task<ErrorOr<Success>> CompleteRegistrationAsync(
        Guid userId, string credentialJson, string? name, CancellationToken cancellationToken);

    /// <summary>
    /// 【匿名】開始 passkey 登入：產生 WebAuthn request options（JSON，供前端 <c>navigator.credentials.get</c>）。
    /// 為<strong>反列舉</strong>，即使 email 未知或未帶 email 也回傳有效 options（usernameless/discoverable）。
    /// </summary>
    Task<string> CreateLoginOptionsAsync(string? email, CancellationToken cancellationToken);

    /// <summary>
    /// 【匿名】完成 passkey 登入：驗證瀏覽器回傳的 assertion credential JSON。成功回傳 userId（供簽發 access/refresh），
    /// 並更新該 passkey 的 sign-count（防重放）。任何失敗回通用 <see cref="ErrorType.Unauthorized"/>。
    /// </summary>
    Task<ErrorOr<Guid>> CompleteLoginAsync(string credentialJson, CancellationToken cancellationToken);

    /// <summary>【已登入】列出使用者已註冊的 passkeys（credentialId 對外以 base64url 表示）。</summary>
    Task<IReadOnlyList<PasskeySummary>> ListAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>【已登入】重新命名指定 passkey。找不到該 passkey 回 <see cref="ErrorType.NotFound"/>。</summary>
    Task<ErrorOr<Success>> RenameAsync(
        Guid userId, string credentialId, string name, CancellationToken cancellationToken);

    /// <summary>【已登入】移除指定 passkey（冪等：不存在亦視為成功）。</summary>
    Task<ErrorOr<Success>> RemoveAsync(Guid userId, string credentialId, CancellationToken cancellationToken);
}

/// <summary>已註冊 passkey 的摘要（供列表/管理）。</summary>
/// <param name="CredentialId">credential 識別碼（base64url）。重新命名／移除時以此指定。</param>
/// <param name="Name">使用者給的易記名稱（可為 null）。</param>
/// <param name="CreatedAt">建立時間（UTC）。</param>
/// <param name="IsBackedUp">此 passkey 是否已被同步備份（例如雲端密碼管理器）。</param>
public sealed record PasskeySummary(string CredentialId, string? Name, DateTimeOffset CreatedAt, bool IsBackedUp);
