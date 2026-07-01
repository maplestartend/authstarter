using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Hosting;

namespace AuthStarter.Api.IntegrationTests;

/// <summary>
/// 以 <see cref="WebApplicationFactory{TEntryPoint}"/> 啟動整個 API，供 M10 跨切面收尾（API 版本化、具名 CORS 原則）的
/// 端到端測試——這些需經真實 HTTP pipeline 才驗得出。設定一個允許的 CORS 來源，並放寬限流避免端到端流程被 429 干擾。
/// 資料庫＝整輪共用的 <see cref="PostgresContainerFixture"/> 容器（由 xUnit assembly fixture 注入），測試間以 Respawn 重置。
/// </summary>
public sealed class CrossCuttingWebAppFactory(PostgresContainerFixture db) : WebApplicationFactory<Program>
{
    /// <summary>測試設定中唯一允許的跨來源來源。</summary>
    public const string AllowedOrigin = "https://allowed.example.com";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(Environments.Development);
        builder.UseSetting("ConnectionStrings:Postgres", db.ConnectionString);
        builder.UseSetting("RateLimiting:Auth:PermitLimit", "1000");
        builder.UseSetting("Cors:AllowedOrigins:0", AllowedOrigin);
    }
}
