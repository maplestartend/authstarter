using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace AuthStarter.Api.Common.Observability;

/// <summary>
/// 註冊 OpenTelemetry：<strong>traces</strong>（ASP.NET Core 進站請求、外送 HttpClient、Npgsql 資料庫指令）與
/// <strong>metrics</strong>（ASP.NET Core、HttpClient、.NET runtime、Npgsql）。設定了 <c>Observability:OtlpEndpoint</c>
/// 才掛上 OTLP 匯出器，否則只建立儀器而不匯出（本機開發無需 collector）。
///
/// <para>
/// <strong>trace 關聯</strong>：ASP.NET Core 儀器會為每個請求建立 Activity，Serilog（compact JSON）會自動把
/// <c>TraceId</c>／<c>SpanId</c> 寫進每行日誌（<c>@tr</c>／<c>@sp</c>），ProblemDetails 亦帶 <c>traceId</c>
/// （見 Program.cs 的 CustomizeProblemDetails）——日誌、錯誤回應與分散式追蹤就此串接。
/// </para>
/// <para>
/// <strong>Npgsql 儀器</strong>：Npgsql 自 7.0 起內建名為「Npgsql」的 <c>ActivitySource</c> 與 <c>Meter</c>，
/// 以名稱訂閱（<c>AddSource</c>／<c>AddMeter</c>）即等同 <c>Npgsql.OpenTelemetry</c> 套件的做法，省一個相依。
/// </para>
/// <para>
/// 日誌本身仍走 Serilog（結構化 JSON 到 stdout，已帶 trace 關聯）；若要把日誌也經 OTLP 送出，加上
/// <c>Serilog.Sinks.OpenTelemetry</c> 即可（刻意留作乾淨的擴充點，不在本里程碑引入第二套日誌管線）。
/// </para>
/// </summary>
public static class ObservabilityServiceCollectionExtensions
{
    private const string NpgsqlSourceName = "Npgsql";

    public static IServiceCollection AddObservability(this IServiceCollection services, IConfiguration configuration)
    {
        var settings = configuration.GetSection(ObservabilitySettings.SectionName).Get<ObservabilitySettings>()
            ?? new ObservabilitySettings();

        Uri? otlpEndpoint = null;
        if (!string.IsNullOrWhiteSpace(settings.OtlpEndpoint))
        {
            if (!Uri.TryCreate(settings.OtlpEndpoint, UriKind.Absolute, out otlpEndpoint))
            {
                throw new InvalidOperationException(
                    $"Observability:OtlpEndpoint is not a valid absolute URI: '{settings.OtlpEndpoint}'.");
            }
        }

        services.AddOpenTelemetry()
            .ConfigureResource(resource => resource.AddService(serviceName: settings.ServiceName))
            .WithTracing(tracing =>
            {
                tracing
                    .AddAspNetCoreInstrumentation()
                    .AddHttpClientInstrumentation()
                    .AddSource(NpgsqlSourceName);

                if (otlpEndpoint is not null)
                {
                    tracing.AddOtlpExporter(exporter => exporter.Endpoint = otlpEndpoint);
                }
            })
            .WithMetrics(metrics =>
            {
                metrics
                    .AddAspNetCoreInstrumentation()
                    .AddHttpClientInstrumentation()
                    .AddRuntimeInstrumentation()
                    .AddMeter(NpgsqlSourceName);

                if (otlpEndpoint is not null)
                {
                    metrics.AddOtlpExporter(exporter => exporter.Endpoint = otlpEndpoint);
                }
            });

        return services;
    }
}
