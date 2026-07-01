namespace AuthStarter.Application.Auth.Common;

/// <summary>
/// 登入／刷新成功後回傳的一對權杖。access 為短期、自包含的 JWT（帶在 <c>Authorization: Bearer</c> 標頭），
/// refresh 為高熵不透明值（用於刷新與登出，資料庫只存其 SHA-256 雜湊）。
/// </summary>
/// <param name="AccessToken">緊湊格式（compact serialization）的 JWT 字串。</param>
/// <param name="AccessTokenExpiresAt">access token 到期的 UTC 時間點。</param>
/// <param name="RefreshToken">不透明的 refresh token（base64url）。</param>
/// <param name="RefreshTokenExpiresAt">refresh token 到期的 UTC 時間點。</param>
/// <param name="TokenType">權杖類型，固定為 <c>Bearer</c>。</param>
public sealed record AuthTokensResponse(
    string AccessToken,
    DateTimeOffset AccessTokenExpiresAt,
    string RefreshToken,
    DateTimeOffset RefreshTokenExpiresAt,
    string TokenType = "Bearer");

/// <summary>用於不帶資料的通用回應（例如註冊：為防列舉，成功與信箱已存在都回傳相同訊息）。</summary>
/// <param name="Message">給用戶端顯示的中性訊息。</param>
public sealed record MessageResponse(string Message);

/// <summary>
/// 登入結果。未啟用 2FA 時 <see cref="RequiresTwoFactor"/> 為 <c>false</c> 且 <see cref="Tokens"/> 帶一對權杖；
/// 已啟用 2FA 時 <see cref="RequiresTwoFactor"/> 為 <c>true</c> 且 <see cref="TwoFactor"/> 帶一枚短命的 MFA 暫時權杖，
/// 用戶端需再以它呼叫 <c>login/2fa</c> 並附上第二因素 code 才能換到真正的權杖。
/// </summary>
/// <param name="RequiresTwoFactor">是否需要第二因素。</param>
/// <param name="Tokens">未啟用 2FA 時的一對權杖（access + refresh）；否則為 <c>null</c>。</param>
/// <param name="TwoFactor">啟用 2FA 時的挑戰資料（MFA 暫時權杖）；否則為 <c>null</c>。</param>
public sealed record LoginResponse(
    bool RequiresTwoFactor,
    AuthTokensResponse? Tokens = null,
    TwoFactorChallenge? TwoFactor = null);

/// <summary>登入第一階段在需要 2FA 時回傳的挑戰：一枚短命的 MFA 暫時權杖與其到期時間。</summary>
/// <param name="MfaToken">短命的 MFA 暫時權杖；以它 + 第二因素 code 呼叫 <c>login/2fa</c>。</param>
/// <param name="ExpiresAt">MFA 暫時權杖到期的 UTC 時間點。</param>
public sealed record TwoFactorChallenge(string MfaToken, DateTimeOffset ExpiresAt);
