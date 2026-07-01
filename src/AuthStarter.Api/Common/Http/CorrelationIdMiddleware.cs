using Serilog.Context;

namespace AuthStarter.Api.Common.Http;

/// <summary>
/// 為每個請求賦予一個 correlation id——取自傳入的 <c>X-Correlation-Id</c> 標頭，
/// 若無則重新產生——並在回應中回傳該值，同時將它推入 Serilog 的
/// <see cref="LogContext"/>，使該請求的每一行日誌都標上此 id。
/// </summary>
public sealed class CorrelationIdMiddleware(RequestDelegate next)
{
    public const string HeaderName = "X-Correlation-Id";

    public async Task InvokeAsync(HttpContext context)
    {
        var correlationId =
            context.Request.Headers.TryGetValue(HeaderName, out var value) && !string.IsNullOrWhiteSpace(value)
                ? value.ToString()
                : Guid.NewGuid().ToString("N");

        context.Items[HeaderName] = correlationId;

        // 在回應開始前設定，使其永遠存在，即使發生錯誤也一樣。
        context.Response.OnStarting(() =>
        {
            context.Response.Headers[HeaderName] = correlationId;
            return Task.CompletedTask;
        });

        using (LogContext.PushProperty("CorrelationId", correlationId))
        {
            await next(context);
        }
    }
}
