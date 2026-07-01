namespace AuthStarter.Api.Common.Cors;

/// <summary>
/// 註冊具名 CORS 原則。允許來源<strong>由設定驅動</strong>（<c>Cors:AllowedOrigins</c>）——精確比對、白名單式；
/// 未設定任何來源即<strong>拒絕所有跨來源請求</strong>（安全預設，絕不 <c>AllowAnyOrigin</c>）。設定中的來源若格式
/// 不正確（非絕對 http/https URI、帶路徑或結尾斜線）即於啟動時<strong>快速失敗</strong>，避免悄悄套用無效來源。
///
/// <para>
/// 刻意<strong>不</strong>啟用 <c>AllowCredentials</c>：本 API 的權杖走 <c>Authorization</c> 標頭／回應主體，不靠 cookie，
/// 故無需附帶認證資訊的跨來源請求。若日後改採 BFF／cookie 模式，才需 <c>AllowCredentials</c> 搭配明確來源
/// （見 README/M13）。原則以名稱 <see cref="PolicyName"/> 註冊，於管線中以 <c>UseCors</c> 套用。
/// </para>
/// </summary>
public static class AppCorsServiceCollectionExtensions
{
    /// <summary>具名 CORS 原則名稱。</summary>
    public const string PolicyName = "DefaultCorsPolicy";

    public static IServiceCollection AddAppCors(this IServiceCollection services, IConfiguration configuration)
    {
        var settings = configuration.GetSection(CorsSettings.SectionName).Get<CorsSettings>() ?? new CorsSettings();

        var origins = settings.AllowedOrigins
            .Where(origin => !string.IsNullOrWhiteSpace(origin))
            .Select(NormalizeAndValidateOrigin)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        services.AddCors(options =>
            options.AddPolicy(PolicyName, policy =>
            {
                if (origins.Length == 0)
                {
                    // 沒有設定任何允許來源＝預設拒絕所有跨來源（不呼叫 WithOrigins 即為空白名單）。
                    return;
                }

                policy
                    .WithOrigins(origins)
                    .AllowAnyHeader()
                    .AllowAnyMethod();
            }));

        return services;
    }

    // 來源必須是絕對 http/https URI，且不含路徑／query／fragment（CORS 來源僅比對 scheme+host+port）。
    private static string NormalizeAndValidateOrigin(string origin)
    {
        if (!Uri.TryCreate(origin, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            || uri.AbsolutePath != "/"
            || !string.IsNullOrEmpty(uri.Query)
            || !string.IsNullOrEmpty(uri.Fragment))
        {
            throw new InvalidOperationException(
                $"Cors:AllowedOrigins contains an invalid origin: '{origin}'. " +
                "Each origin must be an absolute http/https URI without a path, query, or fragment (e.g. 'https://app.example.com').");
        }

        // GetLeftPart(Authority) 產生不含結尾斜線的 scheme://host[:port]，與 CORS 比對所需的標準來源一致。
        return uri.GetLeftPart(UriPartial.Authority);
    }
}
