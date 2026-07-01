using System.Net;
using Microsoft.AspNetCore.HttpOverrides;
using IPNetwork = System.Net.IPNetwork;

namespace AuthStarter.Api.Common.Http;

/// <summary>
/// 設定 <c>ForwardedHeaders</c> 中介層，讓服務在反向代理／負載平衡器之後仍能還原<strong>真實的 client IP 與 scheme</strong>
/// （<c>X-Forwarded-For</c>／<c>X-Forwarded-Proto</c>）。這對限流至關重要：限流以 client IP 分桶，若不還原真實 IP，
/// 同一代理後的所有使用者會共用一個 partition。
///
/// <para>
/// <strong>安全核心</strong>：<c>X-Forwarded-For</c> 是用戶端可任意偽造的標頭，唯有來自<em>受信任</em>代理的值可採信。
/// 框架預設只信任 loopback；額外信任的 proxy／network 必須由設定明確列出（<c>ForwardedHeaders:KnownProxies/KnownNetworks</c>）。
/// 若把所有來源都當可信，攻擊者就能偽造 IP 規避限流——故本擴充<strong>絕不</strong>清空 KnownProxies/KnownNetworks，
/// 只在既有 loopback 之上「加入」設定的可信來源。設定值格式不正確即於啟動時快速失敗。
/// </para>
/// </summary>
public static class ForwardedHeadersServiceCollectionExtensions
{
    public static IServiceCollection AddAppForwardedHeaders(this IServiceCollection services, IConfiguration configuration)
    {
        var settings = configuration.GetSection(ForwardedHeadersSettings.SectionName).Get<ForwardedHeadersSettings>()
            ?? new ForwardedHeadersSettings();

        services.Configure<ForwardedHeadersOptions>(options =>
        {
            options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
            options.ForwardLimit = settings.ForwardLimit;

            // 在框架預設（只信任 loopback）之上，加入設定中列出的可信 proxy／network。
            foreach (var proxy in settings.KnownProxies)
            {
                // 空白項（例如 .env 佔位留空）＝視為未設定而略過，與 CORS 過濾空來源一致（「留空＝停用」）。
                if (string.IsNullOrWhiteSpace(proxy))
                {
                    continue;
                }

                if (!IPAddress.TryParse(proxy, out var ip))
                {
                    throw new InvalidOperationException(
                        $"ForwardedHeaders:KnownProxies contains an invalid IP address: '{proxy}'.");
                }

                options.KnownProxies.Add(ip);
            }

            foreach (var network in settings.KnownNetworks)
            {
                if (string.IsNullOrWhiteSpace(network))
                {
                    continue;
                }

                if (!IPNetwork.TryParse(network, out var parsed))
                {
                    throw new InvalidOperationException(
                        $"ForwardedHeaders:KnownNetworks contains an invalid CIDR network: '{network}'.");
                }

                // .NET 10：KnownNetworks 已棄用（ASPDEPR005），改用採 System.Net.IPNetwork 的 KnownIPNetworks。
                options.KnownIPNetworks.Add(parsed);
            }
        });

        return services;
    }
}
