using System.Globalization;
using System.Threading.RateLimiting;
using Microsoft.Extensions.Options;

namespace AuthStarter.Api.Common.RateLimiting;

/// <summary>
/// 註冊認證端點用的限流原則——<strong>依來源 IP 分桶</strong>的固定時間窗，讓每個 client 各有獨立配額：
/// 既能緩解單一來源的暴力破解，又不會讓一個濫用者用光全域配額而鎖死所有人。超量回 429，並在能取得時
/// 附上 <c>Retry-After</c> 標頭。設定走 Options + <c>ValidateOnStart</c>（誤設即快速失敗）。原則以名稱
/// <see cref="AuthRateLimitOptions.PolicyName"/> 註冊，供 M7 端點透過 <c>[EnableRateLimiting]</c> 套用；
/// 管線中以 <c>UseRateLimiter()</c> 啟用。
/// </summary>
public static class RateLimitingServiceCollectionExtensions
{
    public static IServiceCollection AddAuthRateLimiting(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<AuthRateLimitOptions>()
            .Bind(configuration.GetSection(AuthRateLimitOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddRateLimiter(limiter =>
        {
            limiter.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

            limiter.AddPolicy(AuthRateLimitOptions.PolicyName, httpContext =>
            {
                var options = httpContext.RequestServices
                    .GetRequiredService<IOptions<AuthRateLimitOptions>>().Value;

                // 依來源 IP 分桶。M10 已接上 ForwardedHeaders 中介層：反向代理之後，RemoteIpAddress 會由
                // 受信任 proxy 的 X-Forwarded-For 還原為真實 client IP（信任來源由 ForwardedHeaders:KnownProxies/
                // KnownNetworks 設定把關，未列入者無法偽造），故此 partition key 反映真實 client。
                var partitionKey = httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";

                return RateLimitPartition.GetFixedWindowLimiter(partitionKey, _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = options.PermitLimit,
                    Window = TimeSpan.FromSeconds(options.WindowSeconds),
                    QueueLimit = options.QueueLimit,
                    QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                });
            });

            limiter.OnRejected = (context, _) =>
            {
                if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
                {
                    context.HttpContext.Response.Headers.RetryAfter =
                        ((int)retryAfter.TotalSeconds).ToString(NumberFormatInfo.InvariantInfo);
                }

                return ValueTask.CompletedTask;
            };
        });

        return services;
    }
}
