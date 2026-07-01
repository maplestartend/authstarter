using ErrorOr;

namespace AuthStarter.Application.Common.Interfaces;

/// <summary>
/// 簽發短期的存取用 JWT（access token）與登入第二階段用的 MFA 暫時權杖。Application 層只相依於此 port；
/// 實際的簽章（HS256 + <c>kid</c>、最小 claims）位於 Infrastructure（M5）。refresh token 的生命週期
/// 由獨立的服務負責（M6），與此處的無狀態存取權杖簽發互不相干。
/// </summary>
public interface IJwtTokenService
{
    /// <summary>
    /// 為某位使用者鑄造一枚已簽章的存取權杖。claims 刻意維持最小化——
    /// 主體（<c>sub</c>）、權杖識別碼（<c>jti</c>）與角色——以縮限權杖外洩時的傷害面，
    /// 並避免把 PII 放進這個會四處傳遞的權杖裡。
    /// </summary>
    /// <param name="userId">主體；會成為 <c>sub</c> claim。</param>
    /// <param name="roles">要嵌入的粗粒度角色（可為空）。</param>
    AccessToken CreateAccessToken(Guid userId, IEnumerable<string> roles);

    /// <summary>
    /// 為「已通過密碼、待完成 2FA」的使用者鑄造一枚<strong>短命</strong>的 MFA 暫時權杖（登入第一階段回傳）。
    /// 它刻意使用<strong>獨立的 audience</strong>（<c>{Audience}.2fa</c>）且帶 <c>purpose=mfa_pending</c> claim，
    /// 因此<em>無法</em>當作 access token 通過一般的 JwtBearer 驗章（封死「拿 MFA 權杖直接存取受保護資源」的 2FA 繞過）。
    /// </summary>
    /// <param name="userId">已通過第一階段（密碼）的使用者；會成為 <c>sub</c> claim。</param>
    TwoFactorToken CreateTwoFactorToken(Guid userId);

    /// <summary>
    /// 驗證 MFA 暫時權杖（登入第二階段）。檢查簽章、issuer、專屬 audience、未過期、HS256、以及
    /// <c>purpose=mfa_pending</c>。有效則回傳其 <c>sub</c>（userId）；否則回 <see cref="ErrorType.Unauthorized"/>。
    /// </summary>
    Task<ErrorOr<Guid>> ValidateTwoFactorTokenAsync(string token);
}

/// <summary>一枚已簽章的存取權杖，連同其到期時間，方便呼叫端轉達給用戶端。</summary>
/// <param name="Value">緊湊格式（compact serialization）的 JWT 字串。</param>
/// <param name="ExpiresAt">權杖到期的 UTC 時間點。</param>
public sealed record AccessToken(string Value, DateTimeOffset ExpiresAt);

/// <summary>登入第二階段用的 MFA 暫時權杖，連同其到期時間。短命、獨立 audience，不可當 access token 使用。</summary>
/// <param name="Value">緊湊格式的 JWT 字串。</param>
/// <param name="ExpiresAt">權杖到期的 UTC 時間點。</param>
public sealed record TwoFactorToken(string Value, DateTimeOffset ExpiresAt);
