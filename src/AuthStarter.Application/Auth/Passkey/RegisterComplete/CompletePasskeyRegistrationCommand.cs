using AuthStarter.Application.Common.Messaging;
using ErrorOr;

namespace AuthStarter.Application.Auth.Passkey.RegisterComplete;

/// <summary>
/// 【已登入】完成註冊 passkey：提交瀏覽器產生的 attestation credential JSON（可選地命名）。
/// <see cref="UserId"/> 由 controller 從存取權杖填入；其餘取自請求主體。
/// </summary>
/// <param name="UserId">使用者（取自存取權杖的 <c>sub</c>）。</param>
/// <param name="CredentialJson">瀏覽器 <c>navigator.credentials.create</c> 回傳並序列化的 credential JSON。</param>
/// <param name="Name">給這把 passkey 的易記名稱（可選）。</param>
public sealed record CompletePasskeyRegistrationCommand(Guid UserId, string CredentialJson, string? Name)
    : IRequest<ErrorOr<Success>>;
