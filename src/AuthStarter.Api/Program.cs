using System.Diagnostics;
using System.Text.Json.Serialization;
using AuthStarter.Api.Authorization;
using AuthStarter.Api.Common.Auth;
using AuthStarter.Api.Common.Cors;
using AuthStarter.Api.Common.Errors;
using AuthStarter.Api.Common.Filters;
using AuthStarter.Api.Common.Http;
using AuthStarter.Api.Common.Observability;
using AuthStarter.Api.Common.RateLimiting;
using AuthStarter.Api.Common.Versioning;
using AuthStarter.Application;
using AuthStarter.Infrastructure;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Scalar.AspNetCore;
using Serilog;

// Bootstrap logger：用來捕捉在 host（以及正式 logger）建立之前發生的失敗。
Log.Logger = new LoggerConfiguration()
    .WriteTo.Console()
    .CreateBootstrapLogger();

try
{
    var builder = WebApplication.CreateBuilder(args);

    builder.Host.UseSerilog((context, services, configuration) => configuration
        .ReadFrom.Configuration(context.Configuration)
        .ReadFrom.Services(services)
        .Enrich.FromLogContext());

    // ── 服務 ──────────────────────────────────────────────────────────────
    builder.Services.AddApplication();
    builder.Services.AddInfrastructure(builder.Configuration);

    // JWT bearer 驗章（釘 HS256、ClockSkew=0）。簽發端在 Infrastructure，兩端共用同一份 JwtOptions。
    builder.Services.AddJwtAuthentication();

    // M8d：Google OIDC 外部登入（選配、config-gated）。未設定 client id/secret 即不註冊 scheme（端點回 404）。
    builder.Services.AddGoogleAuthentication(builder.Configuration);

    // M9：具名授權原則 + resource-based owner handler（SecureNotes 的「只有擁有者可存取」）。
    builder.Services.AddAppAuthorization();

    // 認證端點的具名限流原則（"auth"）；M7 端點以 [EnableRateLimiting] 套用。
    builder.Services.AddAuthRateLimiting(builder.Configuration);

    // 全域掛上 ValidationFilter：進入 action 前先跑 FluentValidation，失敗即回 RFC 9457 的 400。
    // enum 以「名稱字串」收發（例如 NoteCategory 的 "Personal"），可讀、自描述，且呼應原生 PostgreSQL enum。
    builder.Services
        .AddControllers(options => options.Filters.Add<ValidationFilter>())
        .AddJsonOptions(options => options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));

    // M10：API 版本化（URL 區段 /api/v1，ApiExplorer 產生 per-version 分組供 OpenAPI/Scalar）。
    builder.Services.AddApiVersioningWithExplorer();

    // M10：具名 CORS 原則（來源由設定驅動、白名單式，未設定即拒絕跨來源）。
    builder.Services.AddAppCors(builder.Configuration);

    // M10：ForwardedHeaders（反向代理後還原真實 client IP/scheme；限流 partition 依此分桶）。
    builder.Services.AddAppForwardedHeaders(builder.Configuration);

    // M10：OpenTelemetry traces/metrics（ASP.NET Core/HttpClient/runtime/Npgsql 儀器；設定端點才經 OTLP 匯出）。
    builder.Services.AddObservability(builder.Configuration);

    builder.Services.AddProblemDetails(options =>
        options.CustomizeProblemDetails = context =>
        {
            context.ProblemDetails.Instance ??= context.HttpContext.Request.Path;
            context.ProblemDetails.Extensions["traceId"] =
                Activity.Current?.Id ?? context.HttpContext.TraceIdentifier;
            if (context.HttpContext.Items.TryGetValue(CorrelationIdMiddleware.HeaderName, out var cid)
                && cid is string correlationId)
            {
                context.ProblemDetails.Extensions["correlationId"] = correlationId;
            }
        });

    builder.Services.AddExceptionHandler<GlobalExceptionHandler>();

    // 每個 API 版本一份 OpenAPI 文件（文件名＝ApiExplorer 分組名 "v1"，內建 OpenApi 依此納入該版端點）。
    // 新增 v2 時：對應 controller 標 [ApiVersion("2.0")] 並在此加一份 AddOpenApi("v2")。
    builder.Services.AddOpenApi("v1", options =>
        options.AddDocumentTransformer((document, _, _) =>
        {
            document.Info.Title = "AuthStarter API";
            document.Info.Version = "v1";
            return Task.CompletedTask;
        }));

    builder.Services.AddHealthChecks();

    var app = builder.Build();

    // ── HTTP pipeline（順序很重要）─────────────────────────────────────────
    // 最先還原反向代理轉發的真實 client IP/scheme，後續的請求日誌與限流 partition 才會正確。
    app.UseForwardedHeaders();

    app.UseSerilogRequestLogging(options =>
        // 預設請求日誌只記方法／路徑／狀態碼／耗時——「不含任何標頭」，故 Authorization／Cookie 等機密標頭永不入日誌。
        // 以下僅補非機密的請求脈絡；切勿在此加入 Authorization／Cookie／Set-Cookie。
        options.EnrichDiagnosticContext = (diagnosticContext, httpContext) =>
        {
            diagnosticContext.Set("RequestHost", httpContext.Request.Host.Value);
            diagnosticContext.Set("RequestScheme", httpContext.Request.Scheme);
            diagnosticContext.Set("ClientIp", httpContext.Connection.RemoteIpAddress?.ToString());
        });
    app.UseMiddleware<CorrelationIdMiddleware>();
    app.UseExceptionHandler();

    if (app.Environment.IsDevelopment())
    {
        // 僅限開發環境的便利做法：在啟動時將 schema 更新到最新。正式環境則改為執行受控的
        // migration bundle（多個複本不應在啟動時競爭 Database.Migrate）。
        await app.Services.MigrateDatabaseAsync();

        app.MapOpenApi();                       // /openapi/v1.json
        app.MapScalarApiReference(options =>    // /scalar/v1
            options.WithTitle("AuthStarter API"));
    }

    if (!app.Environment.IsDevelopment())
    {
        // 僅正式環境送 HSTS（Strict-Transport-Security）：指示瀏覽器後續一律改用 HTTPS，防 SSL stripping／降級。
        // 開發環境刻意不送——HSTS 會被瀏覽器長期快取而破壞 localhost 的 http 存取。
        // TLS 通常在反向代理／ingress 終結；UseForwardedHeaders 已於管線最先還原真實 scheme，故此 header 能正確套用。
        app.UseHsts();
    }

    app.UseHttpsRedirection();

    // CORS 在限流／驗章之前：跨來源的預檢（OPTIONS）需先被回應；具名原則由設定的白名單來源控制。
    app.UseCors(AppCorsServiceCollectionExtensions.PolicyName);

    // 限流在驗章之前：未驗證的端點（如 refresh）也要受保護，且應在耗用認證資源前先擋下洪量請求。
    app.UseRateLimiter();

    // 先驗章（解析 bearer token、建立 ClaimsPrincipal），再做授權判斷。順序很重要。
    app.UseAuthentication();
    app.UseAuthorization();

    app.MapControllers();

    // Liveness = 程序已啟動（不檢查相依項目）。Readiness = 相依項目（例如 Postgres）可正常連線。
    app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false });
    app.MapHealthChecks("/health/ready", new HealthCheckOptions
    {
        Predicate = registration => registration.Tags.Contains("ready"),
    });

    app.Run();
}
catch (Exception ex)
{
    Log.Fatal(ex, "AuthStarter terminated unexpectedly during startup");
}
finally
{
    Log.CloseAndFlush();
}

/// <summary>宣告為 public partial，讓整合測試能夠使用 <c>WebApplicationFactory&lt;Program&gt;</c>。</summary>
public partial class Program;
