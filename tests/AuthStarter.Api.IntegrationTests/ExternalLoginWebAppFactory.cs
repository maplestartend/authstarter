using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Hosting;

namespace AuthStarter.Api.IntegrationTests;

/// <summary>
/// 以 <see cref="WebApplicationFactory{TEntryPoint}"/> 啟動整個 API（Development：暫時性金鑰、Email=Logging、啟動時自動
/// migrate），供 M8d 外部登入（Google OIDC）的端點層級測試。<strong>預設不設定 Google client</strong>（功能關閉）；需要
/// 「啟用」的測試以 <see cref="WebApplicationFactory{TEntryPoint}.WithWebHostBuilder"/> 疊加 dummy client id/secret，即可
/// 驗證 config-gating 與 challenge 導向，而<em>不</em>需真實 Google 憑證。資料庫＝整輪共用的
/// <see cref="PostgresContainerFixture"/> 容器（由 xUnit assembly fixture 注入），測試間以 Respawn 重置。
/// </summary>
public sealed class ExternalLoginWebAppFactory(PostgresContainerFixture db) : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(Environments.Development);
        builder.UseSetting("ConnectionStrings:Postgres", db.ConnectionString);
        // 端點測試會多次打認證端點，放寬限流避免 429 干擾（限流本身另有單獨測試覆蓋）。
        builder.UseSetting("RateLimiting:Auth:PermitLimit", "1000");
    }
}
