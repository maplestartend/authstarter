namespace AuthStarter.Api.Authorization;

/// <summary>具名授權原則的識別字（避免在 controller 與 DI 接線間散落字面字串）。</summary>
public static class AuthorizationPolicies
{
    /// <summary>以資源為基礎的「只有擁有者可存取」原則（搭配 <see cref="ResourceOwnerRequirement"/> 與資源實作 <c>IOwnedResource</c>）。</summary>
    public const string ResourceOwner = "ResourceOwner";

    /// <summary>
    /// 以角色為基礎的「僅限管理員」原則（<c>RequireRole("Admin")</c>）。等同 <c>[Authorize(Roles = "Admin")]</c>，
    /// 但以具名原則集中管理（角色字串只出現在 <c>AddAppAuthorization</c> 一處，避免散落於各 controller）。M9b 的 ListUsers 使用。
    /// </summary>
    public const string AdminOnly = "AdminOnly";

    /// <summary>粗粒度的管理員角色名稱（JWT 以 "role" claim 攜帶，驗章設定 RoleClaimType="role"）。</summary>
    public const string AdminRole = "Admin";
}
