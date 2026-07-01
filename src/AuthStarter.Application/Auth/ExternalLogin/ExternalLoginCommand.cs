using AuthStarter.Application.Auth.Common;
using AuthStarter.Application.Common.Messaging;
using ErrorOr;

namespace AuthStarter.Application.Auth.ExternalLogin;

/// <summary>
/// 以外部身分提供者（例如 Google OIDC）完成登入。這是一個<strong>無參數的標記 command</strong>——外部身分不是用戶端
/// 提供的 body，而是 OAuth 回呼後暫存於請求的 external cookie；handler 透過 <c>IExternalAuthService</c> 從目前請求讀出
/// （同 <c>ICurrentUser</c> 風格的請求範圍 port），故 controller 維持薄、所有 Application 互動皆經 <c>ISender</c>。
/// 未啟用 2FA 者直接回一對權杖；已啟用 2FA 者回 MFA 暫時權杖挑戰（與密碼登入一致，見 <see cref="LoginResponse"/>，
/// 封死「Google 登入繞過 2FA」）。無進行中的外部登入或任何失敗一律回通用未授權。
/// </summary>
public sealed record ExternalLoginCommand : IRequest<ErrorOr<LoginResponse>>;
