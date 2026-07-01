using Microsoft.AspNetCore.Authorization;

namespace AuthStarter.Api.Authorization;

/// <summary>
/// 「目前使用者必須是該資源的擁有者」的授權需求（marker）。由 <see cref="ResourceOwnerAuthorizationHandler"/>
/// 針對實作 <c>IOwnedResource</c> 的資源強制執行——表達 roles/claims 表達不了的 owner 規則（M9）。
/// </summary>
internal sealed class ResourceOwnerRequirement : IAuthorizationRequirement;
