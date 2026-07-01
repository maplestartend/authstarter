using AuthStarter.Domain.Common;
using Microsoft.AspNetCore.Authorization;

namespace AuthStarter.Api.Authorization;

/// <summary>
/// 以資源為基礎的授權 handler：唯有當目前使用者的 <c>sub</c>（取自 access token；驗章設定 NameClaimType=sub）等於
/// 資源的 <see cref="IOwnedResource.OwnerId"/> 時才通過。這表達了 roles/claims 表達不了的「只有擁有者能存取」規則
/// （面試 talking point）。userId <strong>一律取自權杖</strong>，不信任請求提供的 id。未通過時<em>不</em>呼叫
/// <c>Succeed</c>（亦不呼叫 Fail，讓其他 handler 仍有機會通過——本原則目前只有此單一 handler）。
/// </summary>
internal sealed class ResourceOwnerAuthorizationHandler
    : AuthorizationHandler<ResourceOwnerRequirement, IOwnedResource>
{
    protected override Task HandleRequirementAsync(
        AuthorizationHandlerContext context, ResourceOwnerRequirement requirement, IOwnedResource resource)
    {
        if (Guid.TryParse(context.User.FindFirst("sub")?.Value, out var userId) && userId == resource.OwnerId)
        {
            context.Succeed(requirement);
        }

        return Task.CompletedTask;
    }
}
