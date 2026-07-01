using AuthStarter.Application.Common.Messaging;
using ErrorOr;

namespace AuthStarter.Application.Auth.Passkey.RegisterBegin;

/// <summary>
/// 【已登入】開始註冊 passkey：回傳 WebAuthn creation options（JSON 字串）。
/// <see cref="UserId"/> 由 controller 從存取權杖填入，非來自請求主體。
/// </summary>
/// <param name="UserId">發起註冊的使用者（取自存取權杖的 <c>sub</c>）。</param>
public sealed record BeginPasskeyRegistrationCommand(Guid UserId) : IRequest<ErrorOr<string>>;
