using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Hosting;

namespace AuthStarter.Api.IntegrationTests;

/// <summary>
/// 以 <see cref="WebApplicationFactory{TEntryPoint}"/> 啟動整個 API（Development：暫時性金鑰、Email=Logging、啟動時自動
/// migrate），供認證流程（register/login/refresh/logout/2FA）的端到端測試——這些需經真實 HTTP pipeline 才能驗證
/// controller→handler→service 的整條接線、JWT 簽發與 refresh 輪替/重用偵測。資料庫＝整輪共用的
/// <see cref="PostgresContainerFixture"/> 容器（由 xUnit assembly fixture 注入），測試間以 Respawn 重置。
/// </summary>
public sealed class AuthWebAppFactory(PostgresContainerFixture db) : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(Environments.Development);
        builder.UseSetting("ConnectionStrings:Postgres", db.ConnectionString);
        // 端到端流程多次打認證端點，放寬限流避免 429 干擾（限流本身另有單獨測試覆蓋）。
        builder.UseSetting("RateLimiting:Auth:PermitLimit", "1000");
    }
}
