namespace AuthStarter.Api.Common.Cors;

/// <summary>
/// CORS 設定（繫結自設定區段 <c>Cors</c>）。<see cref="AllowedOrigins"/> 為精確比對的允許來源
/// （scheme+host+port，不含路徑／結尾斜線）。空清單＝拒絕所有跨來源請求（安全預設）。
/// </summary>
public sealed class CorsSettings
{
    public const string SectionName = "Cors";

    /// <summary>允許跨來源存取的來源清單；空＝拒絕所有跨來源。</summary>
    public IReadOnlyList<string> AllowedOrigins { get; init; } = [];
}
