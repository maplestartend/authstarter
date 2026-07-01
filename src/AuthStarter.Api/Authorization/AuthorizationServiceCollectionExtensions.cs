using Microsoft.AspNetCore.Authorization;

namespace AuthStarter.Api.Authorization;

/// <summary>
/// 註冊本應用程式的授權原則與 handler。以 <c>AddAuthorizationBuilder</c> 定義具名原則：
/// <see cref="AuthorizationPolicies.AdminOnly"/>（以角色為基礎的粗分組）與
/// <see cref="AuthorizationPolicies.ResourceOwner"/>（以資源為基礎、roles/claims 表達不了的「只有擁有者可存取」，
/// 由 <see cref="ResourceOwnerAuthorizationHandler"/> 強制執行，無狀態 → Singleton）。
/// </summary>
public static class AuthorizationServiceCollectionExtensions
{
    public static IServiceCollection AddAppAuthorization(this IServiceCollection services)
    {
        services.AddAuthorizationBuilder()
            // M9b：管理員專用（粗粒度角色檢查）。具名原則讓角色字串集中於此一處。
            .AddPolicy(AuthorizationPolicies.AdminOnly, policy =>
                policy.RequireRole(AuthorizationPolicies.AdminRole))
            .AddPolicy(AuthorizationPolicies.ResourceOwner, policy =>
                policy.AddRequirements(new ResourceOwnerRequirement()));

        services.AddSingleton<IAuthorizationHandler, ResourceOwnerAuthorizationHandler>();

        return services;
    }
}
