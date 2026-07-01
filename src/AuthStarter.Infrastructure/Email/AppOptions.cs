using System.ComponentModel.DataAnnotations;

namespace AuthStarter.Infrastructure.Email;

/// <summary>
/// 應用程式對外的公開位址設定，繫結自 <c>App</c> 區段。用來組裝信件中的確認／重設連結。
/// <see cref="PublicBaseUrl"/> 應為使用者實際造訪的前端／API 公開網址（含 scheme），連結路徑指向會
/// 呼叫對應 API 端點的前端頁面。皆為非機密設定。
/// </summary>
public sealed class AppOptions
{
    public const string SectionName = "App";

    /// <summary>對外公開的基底網址（例如 <c>https://app.example.com</c>），用以組裝信件連結。必填且須為絕對 URL。</summary>
    [Required]
    public string PublicBaseUrl { get; set; } = string.Empty;

    /// <summary>信箱確認連結的路徑（前端頁面，會帶 <c>userId</c> 與 <c>token</c> 查詢字串並呼叫確認端點）。</summary>
    public string EmailConfirmationPath { get; set; } = "/confirm-email";

    /// <summary>密碼重設連結的路徑（前端頁面，會帶 <c>email</c> 與 <c>token</c> 查詢字串並呼叫重設端點）。</summary>
    public string PasswordResetPath { get; set; } = "/reset-password";
}
