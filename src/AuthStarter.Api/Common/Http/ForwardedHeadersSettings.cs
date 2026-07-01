namespace AuthStarter.Api.Common.Http;

/// <summary>
/// ForwardedHeaders 設定（繫結自設定區段 <c>ForwardedHeaders</c>）。當服務部署在反向代理／負載平衡器之後時，
/// 列出受信任的 proxy IP（<see cref="KnownProxies"/>）與／或網段（<see cref="KnownNetworks"/>，CIDR）才會採信
/// <c>X-Forwarded-For</c> 還原出的真實 client IP（限流以此 IP 分桶）。皆空＝只信任 loopback（框架預設）。
/// </summary>
public sealed class ForwardedHeadersSettings
{
    public const string SectionName = "ForwardedHeaders";

    /// <summary>受信任的反向代理 IP（精確比對）。</summary>
    public IReadOnlyList<string> KnownProxies { get; init; } = [];

    /// <summary>受信任的反向代理網段（CIDR，例如 <c>10.0.0.0/8</c>）。</summary>
    public IReadOnlyList<string> KnownNetworks { get; init; } = [];

    /// <summary>允許向前回溯的代理層數（預設 1，單層代理）。</summary>
    public int ForwardLimit { get; init; } = 1;
}
