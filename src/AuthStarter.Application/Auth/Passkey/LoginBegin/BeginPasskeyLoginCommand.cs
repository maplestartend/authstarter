using AuthStarter.Application.Common.Messaging;

namespace AuthStarter.Application.Auth.Passkey.LoginBegin;

/// <summary>
/// 【匿名】開始 passkey 登入：回傳 WebAuthn request options（JSON 字串）。為反列舉，即使未帶 email 或 email 未知，
/// 也回傳有效的 options（usernameless/discoverable），不會因此洩漏該 email 是否存在或有無 passkey。
/// </summary>
/// <param name="Email">可選的提示 email（提供時會帶入該使用者的 allow-credentials）。</param>
public sealed record BeginPasskeyLoginCommand(string? Email) : IRequest<string>;
