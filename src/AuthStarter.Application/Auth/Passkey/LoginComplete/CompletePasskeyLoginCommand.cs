using AuthStarter.Application.Auth.Common;
using AuthStarter.Application.Common.Messaging;
using ErrorOr;

namespace AuthStarter.Application.Auth.Passkey.LoginComplete;

/// <summary>
/// 【匿名】完成 passkey 登入：提交瀏覽器產生的 assertion credential JSON。驗證通過即視為<strong>強認證</strong>
/// （passkey 為 phishing-resistant 因子），直接換發一對權杖、<em>不</em>再要求 2FA。任何失敗一律回通用未授權。
/// </summary>
/// <param name="CredentialJson">瀏覽器 <c>navigator.credentials.get</c> 回傳並序列化的 credential JSON。</param>
public sealed record CompletePasskeyLoginCommand(string CredentialJson) : IRequest<ErrorOr<AuthTokensResponse>>;
