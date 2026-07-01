using ErrorOr;

namespace AuthStarter.Application.Common.Interfaces;

/// <summary>
/// 外部身分提供者（OIDC／OAuth，例如 Google）登入的 port：把「從目前請求讀出外部身分」與「將外部身分對應到本地
/// 帳號（find-or-create + 連結）」兩件 Identity／HTTP 相依的工作包進 Application 介面，讓
/// <c>Microsoft.AspNetCore.Identity</c> 與 OAuth 處理流程不滲入 Application/Domain。實作位於 Infrastructure/Identity
/// （內部包 <c>SignInManager&lt;AppUser&gt;</c> + <c>UserManager&lt;AppUser&gt;</c>），註冊為 Scoped。
/// <para>
/// 驗證後一律自簽我們的 JWT（不種 Identity 登入 cookie），與 passkey（M8c）做法一致——外部登入只是「取得身分」的
/// 另一種入口。是否啟用由 API 組合根依設定決定（未設定 Google client 即不註冊 scheme，端點回 404）。
/// </para>
/// </summary>
public interface IExternalAuthService
{
    /// <summary>
    /// 從目前的 HTTP 請求讀出外部登入資訊（OAuth 回呼後，外部身分已暫存在 <c>IdentityConstants.ExternalScheme</c> cookie）。
    /// 成功回傳描述子（含 provider、provider key、信箱、信箱是否已由 IdP 驗證、顯示名稱）；若無進行中的外部登入
    /// （cookie 缺漏／過期）回傳 <c>null</c>，由呼叫端回通用未授權。讀取後會清掉該短命的外部 cookie（best-effort）。
    /// </summary>
    Task<ExternalLoginDescriptor?> ReadExternalLoginAsync(CancellationToken cancellationToken);

    /// <summary>
    /// 把外部身分對應到本地帳號並回傳已認證使用者（含角色，供簽發 access token）。流程：
    /// <list type="number">
    /// <item>以 (provider, providerKey) 找既有連結 → 直接回該使用者（回訪）。</item>
    /// <item>否則以信箱找既有本地帳號 → 連結此外部登入並確保信箱標記為已確認 → 回該使用者。</item>
    /// <item>否則建立新帳號（無密碼、信箱標記已確認）並連結外部登入 → 回新使用者。</item>
    /// </list>
    /// <strong>安全要求</strong>：只有 IdP 回報<em>信箱已驗證</em>（<see cref="ExternalLoginDescriptor.EmailVerified"/>=true）才允許
    /// 連結或建帳，否則回 <see cref="ErrorType.Unauthorized"/>（<c>external_login.email_not_verified</c>）——封死「用未驗證
    /// 信箱劫持他人帳號」。並發的相同外部登入會收斂到同一使用者（撞唯一約束時改以重新查詢解決，不外溢為 5xx）。
    /// </summary>
    Task<ErrorOr<AuthenticatedUser>> FindOrCreateAsync(
        ExternalLoginDescriptor descriptor, CancellationToken cancellationToken);
}

/// <summary>
/// 從外部身分提供者讀出的登入描述子（已從 OAuth 回呼的外部 principal 萃取為與框架無關的扁平資料）。
/// </summary>
/// <param name="Provider">外部登入提供者識別字（例如 <c>Google</c>）。</param>
/// <param name="ProviderKey">該提供者下使用者的穩定唯一鍵（例如 Google 的 <c>sub</c>）。</param>
/// <param name="Email">IdP 回報的信箱（可能為 <c>null</c>）。</param>
/// <param name="EmailVerified">IdP 是否回報此信箱已驗證；<strong>連結／建帳的前提</strong>。</param>
/// <param name="DisplayName">IdP 回報的顯示名稱（可能為 <c>null</c>；目前僅供日後擴充，未持久化）。</param>
public sealed record ExternalLoginDescriptor(
    string Provider,
    string ProviderKey,
    string? Email,
    bool EmailVerified,
    string? DisplayName);
