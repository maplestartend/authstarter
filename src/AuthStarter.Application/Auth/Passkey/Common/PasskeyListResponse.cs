using AuthStarter.Application.Common.Interfaces;

namespace AuthStarter.Application.Auth.Passkey.Common;

/// <summary>使用者已註冊的 passkeys 清單回應。</summary>
/// <param name="Passkeys">passkey 摘要清單（每筆的 credentialId 為 base64url，供改名／移除指定）。</param>
public sealed record PasskeyListResponse(IReadOnlyList<PasskeySummary> Passkeys);
