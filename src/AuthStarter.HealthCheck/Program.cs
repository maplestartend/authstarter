// AuthStarter 容器健康探針。
//
// chiseled 執行期映像沒有 shell 或 curl，無法用傳統的 shell 式 HEALTHCHECK 指令。這個自包含的小型
// console 程式改用映像內既有的 dotnet 主機執行：對應用的就緒端點發一次 HTTP 請求，回應 200 即視為
// 健康（結束碼 0），否則不健康（結束碼 1）。Dockerfile 的 HEALTHCHECK 與 docker-compose 的
// healthcheck 都呼叫它。
//
// 預設探測就緒端點（/health/ready，會檢查 Postgres 連線）；正式 K8s 環境應改為分離的探針——
// livenessProbe 打 /health/live（只看程序存活，避免 DB 短暫抖動誤殺容器）、readinessProbe 打
// /health/ready（DB 可連線才導流）。詳見 README 的部署章節。
using System.Net;

// 預設打本機 8080 的就緒端點；可用 HEALTHCHECK_URL 覆寫（與 Dockerfile 的 ASPNETCORE_HTTP_PORTS 對齊）。
var url = Environment.GetEnvironmentVariable("HEALTHCHECK_URL")
          ?? "http://localhost:8080/health/ready";

try
{
    using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
    using var response = await client.GetAsync(new Uri(url));
    if (response.StatusCode == HttpStatusCode.OK)
    {
        return 0;
    }

    await Console.Error.WriteLineAsync($"健康探針：HTTP {(int)response.StatusCode}（{url}）");
    return 1;
}
#pragma warning disable CA1031 // 健康探針：任何失敗（連線被拒／逾時／DNS）都應一律視為不健康。
catch (Exception ex)
#pragma warning restore CA1031
{
    await Console.Error.WriteLineAsync($"健康探針失敗：{ex.Message}");
    return 1;
}
