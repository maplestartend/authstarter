using AuthStarter.Application.Auth.Passkey.Common;
using AuthStarter.Application.Common.Messaging;

namespace AuthStarter.Application.Auth.Passkey.ListPasskeys;

/// <summary>【已登入】列出目前使用者已註冊的 passkeys。<see cref="UserId"/> 由 controller 從存取權杖填入。</summary>
/// <param name="UserId">使用者（取自存取權杖的 <c>sub</c>）。</param>
public sealed record ListPasskeysQuery(Guid UserId) : IRequest<PasskeyListResponse>;
