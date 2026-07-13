namespace AuthStarter.Api.Common.Demo;

/// <summary>
/// 同源 demo UI 設定（繫結自設定區段 <c>Demo:Ui</c>）。啟用時以 ASP.NET 靜態檔案從 <c>wwwroot/</c>
/// 供應一個零建置、零 CDN 依賴的單頁示範介面（註冊／登入／2FA／passkey／加密筆記），並把信件連結會
/// 落地的 <c>/confirm-email</c>、<c>/reset-password</c> 兩條路徑 fallback 到同一頁。預設 <c>false</c>＝
/// 完全不掛任何靜態檔案 middleware／fallback 端點，行為與純 API 完全一致；Development 於
/// <c>appsettings.Development.json</c> 開啟以便本機直接瀏覽。
/// </summary>
/// <remarks>
/// UI 必須與 API <strong>同源</strong>：passkey 的 WebAuthn challenge 暫存在 Identity 的 Data Protection
/// cookie，而本專案的 CORS 原則刻意不允許 credentials——跨網域 SPA 拿不到 challenge cookie，
/// passkey 流程只有同源頁面能完成。
/// </remarks>
public sealed class DemoUiSettings
{
    public const string SectionName = "Demo:Ui";

    /// <summary>是否供應 <c>wwwroot/</c> 的同源 demo UI。預設 <c>false</c>（純 API，行為不變）。</summary>
    public bool Enabled { get; init; }
}
