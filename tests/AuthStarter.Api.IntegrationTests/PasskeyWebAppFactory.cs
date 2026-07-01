using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace AuthStarter.Api.IntegrationTests;

/// <summary>
/// 以 <see cref="WebApplicationFactory{TEntryPoint}"/> 對真實 HTTP pipeline 啟動整個 API（Development 環境：暫時性金鑰、
/// Email=Logging、啟動時自動 migrate）。供 passkey 端到端測試使用——passkey 的 WebAuthn challenge 狀態存在 cookie，
/// 必須經過真實管線（cookie 來回）才能驗證，無法用純 DI 容器測試。資料庫＝整輪共用的
/// <see cref="PostgresContainerFixture"/> 容器（由 xUnit assembly fixture 注入），測試間以 Respawn 重置。
/// </summary>
public sealed class PasskeyWebAppFactory(PostgresContainerFixture db) : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // Development：套用 appsettings.Development.json（暫時性 JWT/Crypto 金鑰、Email=Logging），且啟動時 migrate。
        builder.UseEnvironment(Environments.Development);

        builder.UseSetting("ConnectionStrings:Postgres", db.ConnectionString);
        // 端到端流程多次打認證端點，放寬限流避免 429 干擾（限流本身另有單獨測試覆蓋）。
        builder.UseSetting("RateLimiting:Auth:PermitLimit", "1000");
        // passkey RP/origin：留空＝由 host header 推導（TestServer 為 localhost）。
        builder.UseSetting("Passkey:ServerDomain", string.Empty);

        // TestServer 為 http://localhost；Identity 預設的 origin 驗證會拒絕 http origin。origin 驗證是 Identity
        // 內建、且與部署環境相關的控制（正式環境依賴它 + host-header 驗證），非本專案程式碼；此處於測試放行 origin，
        // 讓 E2E 聚焦在真正的整合風險——attestation/assertion 的密碼學 round-trip 與我們的 JWT 簽發。
        builder.ConfigureTestServices(services =>
            services.Configure<IdentityPasskeyOptions>(options =>
                options.ValidateOrigin = _ => ValueTask.FromResult(true)));
    }
}
