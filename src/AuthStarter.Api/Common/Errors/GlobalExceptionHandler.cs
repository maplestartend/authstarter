using Microsoft.AspNetCore.Diagnostics;

namespace AuthStarter.Api.Common.Errors;

/// <summary>
/// 最終防線處理常式：將任何未處理的例外轉換為 RFC 9457 problem+json
/// 回應（HTTP 500），於伺服器端記錄完整例外，且絕不將例外
/// 詳細資訊（訊息／堆疊）洩漏給用戶端。
/// </summary>
public sealed class GlobalExceptionHandler(
    IProblemDetailsService problemDetailsService,
    ILogger<GlobalExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        logger.LogError(
            exception,
            "Unhandled exception while processing {Method} {Path}",
            httpContext.Request.Method,
            httpContext.Request.Path);

        httpContext.Response.StatusCode = StatusCodes.Status500InternalServerError;

        return await problemDetailsService.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            ProblemDetails =
            {
                Title = "An unexpected error occurred.",
                Status = StatusCodes.Status500InternalServerError,
                Type = "https://datatracker.ietf.org/doc/html/rfc9457#section-3",
            },
        });
    }
}
