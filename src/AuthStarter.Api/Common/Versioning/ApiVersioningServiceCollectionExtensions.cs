using Asp.Versioning;

namespace AuthStarter.Api.Common.Versioning;

/// <summary>
/// 設定 API 版本化——以 <strong>URL 區段</strong>（<c>/api/v1/...</c>）表達版本，面試官一眼可辨、對 client 也最直白。
/// 預設版本 1.0；<c>ReportApiVersions</c> 讓回應帶上 <c>api-supported-versions</c> 標頭；ApiExplorer 以
/// <c>'v'VVV</c> 產生分組名（v1、v2…）並把版本代回 URL，使每個版本擁有<strong>各自的 OpenAPI 文件</strong>
/// （文件名＝分組名，內建 <c>Microsoft.AspNetCore.OpenApi</c> 依此納入端點）。
///
/// <para>
/// 目前僅有 v1。新增 v2 的成本很低：在對應 controller 標 <c>[ApiVersion("2.0")]</c>、在 Program.cs 加一個
/// <c>AddOpenApi("v2")</c> 文件即可——這正是「版本化函式庫優於到處寫死 <c>api/v1</c>」的價值
/// （HS256→RS256 之外的另一個擴展 talking point）。
/// </para>
/// </summary>
public static class ApiVersioningServiceCollectionExtensions
{
    public static IServiceCollection AddApiVersioningWithExplorer(this IServiceCollection services)
    {
        services
            .AddApiVersioning(options =>
            {
                options.DefaultApiVersion = new ApiVersion(1, 0);
                // URL 一律帶版本區段，但仍宣告預設版本，讓未指定時有明確語意。
                options.AssumeDefaultVersionWhenUnspecified = true;
                // 在回應標頭回報支援／棄用的版本，方便 client 規劃遷移。
                options.ReportApiVersions = true;
                // 版本來源＝URL 區段 v{version:apiVersion}（不採 query string／header，路由最直觀）。
                options.ApiVersionReader = new UrlSegmentApiVersionReader();
            })
            // 啟用 MVC controller 的版本化慣例。
            .AddMvc()
            // ApiExplorer：產生版本分組（給 OpenAPI／Scalar），並把 v{version} 代換成實際版本。
            .AddApiExplorer(options =>
            {
                options.GroupNameFormat = "'v'VVV";
                options.SubstituteApiVersionInUrl = true;
            });

        return services;
    }
}
