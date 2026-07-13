using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Hosting;

namespace AuthStarter.Api.IntegrationTests;

/// <summary>
/// 啟用 <c>Demo:SeedUser</c> 的 API factory（其餘同 <see cref="AuthWebAppFactory"/>：Development、共用容器連線字串、
/// 放寬限流），供 demo seed 帳號的端到端測試——驗證啟動流程確實建立「信箱已確認、可直接登入」的示範帳號，
/// 且 seed 具冪等性。
/// </summary>
public sealed class DemoSeedWebAppFactory(PostgresContainerFixture db) : WebApplicationFactory<Program>
{
    /// <summary>demo 帳號信箱（測試常數；正式部署由 Demo__SeedUser__* 環境變數提供）。</summary>
    public const string DemoEmail = "demo-seed-e2e@example.com";

    /// <summary>demo 帳號密碼（須通過 Identity 密碼政策：長度 ≥ 12）。</summary>
    public const string DemoPassword = "Demo-Seed-E2E-Passw0rd";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(Environments.Development);
        builder.UseSetting("ConnectionStrings:Postgres", db.ConnectionString);
        builder.UseSetting("RateLimiting:Auth:PermitLimit", "1000");
        builder.UseSetting("Demo:SeedUser:Enabled", "true");
        builder.UseSetting("Demo:SeedUser:Email", DemoEmail);
        builder.UseSetting("Demo:SeedUser:Password", DemoPassword);
    }
}
