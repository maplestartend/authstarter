namespace AuthStarter.Api.Common.Observability;

/// <summary>
/// OpenTelemetry 設定（繫結自設定區段 <c>Observability</c>）。<see cref="OtlpEndpoint"/> 留空時仍會建立
/// 儀器（traces/metrics）但<strong>不匯出</strong>——本機開發不需先架 collector；設定端點（例如
/// <c>http://localhost:4317</c>）即透過 OTLP 匯出。<see cref="ServiceName"/> 標示 telemetry 的 resource。
/// </summary>
public sealed class ObservabilitySettings
{
    public const string SectionName = "Observability";

    /// <summary>telemetry resource 的服務名稱。</summary>
    public string ServiceName { get; init; } = "AuthStarter";

    /// <summary>OTLP 匯出端點；留空＝只儀器不匯出。</summary>
    public string? OtlpEndpoint { get; init; }
}
