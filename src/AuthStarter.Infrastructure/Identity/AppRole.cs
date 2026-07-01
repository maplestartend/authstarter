using Microsoft.AspNetCore.Identity;

namespace AuthStarter.Infrastructure.Identity;

/// <summary>應用程式角色 — 疊加在以原則為基礎的授權之上的粗粒度分組（例如 <c>Admin</c>）。</summary>
public sealed class AppRole : IdentityRole<Guid>
{
}
