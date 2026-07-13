namespace AuthStarter.Api.Common.Docs;

/// <summary>
/// API 文件設定（繫結自設定區段 <c>Docs</c>）。OpenAPI 文件與 Scalar UI 在 Development 一律開啟；
/// 非 Development 預設關閉，僅在 <see cref="Enabled"/> 為 <c>true</c> 時開啟——供「公開 demo」這類
/// 刻意要把文件曝露在正式環境的部署使用。本旗標只影響文件端點，<strong>不</strong>影響
/// 開發環境限定的自動 migrate（那仍只在 Development）。
/// </summary>
public sealed class DocsSettings
{
    public const string SectionName = "Docs";

    /// <summary>是否在非 Development 環境也開啟 OpenAPI + Scalar 文件端點。預設 <c>false</c>。</summary>
    public bool Enabled { get; init; }
}
