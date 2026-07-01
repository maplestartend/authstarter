using ErrorOr;

namespace AuthStarter.Application.Common.Interfaces;

/// <summary>
/// 對 ASP.NET Core Identity「使用者／憑證儲存層」的 port：建立帳號、驗證登入憑證、查角色。
/// Application 層只相依此介面，實作（內部包 <c>UserManager&lt;AppUser&gt;</c>）位於 Infrastructure/Identity（M7），
/// 讓 <c>Microsoft.AspNetCore.Identity</c> 不滲入 Application、維持 Domain/Application 純淨。密碼以自訂的
/// Argon2id <c>IPasswordHasher</c> 雜湊；驗證憑證時尊重帳號鎖定，並在雜湊成本不足時透明重雜湊。
/// </summary>
public interface IIdentityService
{
    /// <summary>
    /// 以 email 與明文密碼建立新使用者。成功回傳新使用者 id；信箱已存在回傳
    /// <see cref="ErrorType.Conflict"/>（code <c>identity.duplicate_email</c>，由呼叫端決定是否對外隱藏以防列舉）；
    /// 密碼不符 Identity 複雜度規則回傳 <see cref="ErrorType.Validation"/>（與帳號是否存在無關，可安全回報）。
    /// </summary>
    Task<ErrorOr<Guid>> RegisterAsync(string email, string password, CancellationToken cancellationToken);

    /// <summary>
    /// 驗證登入憑證並<strong>尊重帳號鎖定</strong>（失敗累計、達門檻即鎖定一段時間）。成功回傳已認證使用者
    /// （含角色，供呼叫端簽發 access token）；任何失敗（帳號不存在／密碼錯／已鎖定／<strong>信箱未確認</strong>）
    /// 一律回傳<strong>通用</strong>的 <see cref="ErrorType.Unauthorized"/>（code <c>auth.invalid_credentials</c>），
    /// 不洩漏失敗原因以防帳號列舉。帳號不存在時仍執行一次等量的雜湊運算以等化回應時間（緩解 timing 列舉）。
    /// <para>
    /// 自 M8a 起 <c>IdentityOptions.SignIn.RequireConfirmedEmail = true</c>：密碼正確但信箱<em>未確認</em>者
    /// 同樣回傳通用未授權（不洩漏「帳號存在且密碼正確但未確認」）。使用者的復原路徑是
    /// <see cref="CreateEmailConfirmationTokenAsync"/> 背後的「重寄確認信」端點。
    /// </para>
    /// </summary>
    Task<ErrorOr<AuthenticatedUser>> ValidateCredentialsAsync(string email, string password, CancellationToken cancellationToken);

    /// <summary>取得某使用者的角色（refresh 輪替後簽發新 access token 時使用）；找不到使用者時回傳空集合。</summary>
    Task<IReadOnlyList<string>> GetRolesAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>
    /// 為指定信箱產生一枚信箱確認 token，並包成可寄送的 <see cref="EmailConfirmationTicket"/>（token 已 URL-safe 編碼）。
    /// 找不到帳號<em>或</em>信箱已確認時回傳 <c>null</c>——呼叫端據此一律回通用訊息（反列舉），不洩漏帳號狀態。
    /// </summary>
    Task<EmailConfirmationTicket?> CreateEmailConfirmationTokenAsync(string email, CancellationToken cancellationToken);

    /// <summary>
    /// 以 userId + 確認 token 確認信箱。token 無效／過期或帳號不存在一律回傳<strong>相同的通用</strong>
    /// <see cref="ErrorType.Validation"/>（code <c>auth.invalid_confirmation_token</c>），不區分原因以防列舉。
    /// </summary>
    Task<ErrorOr<Success>> ConfirmEmailAsync(Guid userId, string token, CancellationToken cancellationToken);

    /// <summary>
    /// 為指定信箱產生一枚密碼重設 token，並包成可寄送的 <see cref="PasswordResetTicket"/>（token 已 URL-safe 編碼）。
    /// 找不到帳號<em>或</em>信箱<strong>尚未確認</strong>時回傳 <c>null</c>（不寄重設信到未驗證的信箱；呼叫端回通用訊息）。
    /// </summary>
    Task<PasswordResetTicket?> CreatePasswordResetTokenAsync(string email, CancellationToken cancellationToken);

    /// <summary>
    /// 以 email + 重設 token 設定新密碼。成功回傳該使用者的 id（供呼叫端撤銷其所有 refresh token）。
    /// token 無效／過期或帳號不存在一律回傳通用的 <see cref="ErrorType.Validation"/>
    /// （code <c>auth.invalid_reset_token</c>）；新密碼不符複雜度規則則回傳對應的驗證錯誤
    /// （此時請求者已持有有效 token，可安全回報而不洩漏帳號存在與否）。
    /// </summary>
    Task<ErrorOr<Guid>> ResetPasswordAsync(string email, string token, string newPassword, CancellationToken cancellationToken);
}

/// <summary>通過憑證驗證的使用者：其 id 與角色（會嵌入 access token 的最小資訊）。</summary>
/// <param name="UserId">使用者主體；會成為 access token 的 <c>sub</c> claim。</param>
/// <param name="Roles">使用者的粗粒度角色（可為空）。</param>
public sealed record AuthenticatedUser(Guid UserId, IReadOnlyList<string> Roles);
