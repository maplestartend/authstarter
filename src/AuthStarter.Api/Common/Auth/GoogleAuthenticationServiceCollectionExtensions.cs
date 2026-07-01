using AuthStarter.Api.Controllers;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;

namespace AuthStarter.Api.Common.Auth;

/// <summary>
/// 設定 Google OIDC 外部登入——<strong>選配、config-gated</strong>：唯有同時設定了
/// <c>Authentication:Google:ClientId</c> 與 <c>Authentication:Google:ClientSecret</c> 才註冊 Google scheme；
/// 未設定時不註冊（外部登入端點將回 404，功能等同關閉）。client id/secret 為機密，來自 env／user-secrets，
/// <em>不</em>進 appsettings／版控（見 <c>.env.example</c> 佔位）。
///
/// <para>
/// 外部身分在 OAuth 回呼後暫存於 Identity 的 external cookie（<see cref="IdentityConstants.ExternalScheme"/>，
/// 由 <c>AddJwtAuthentication</c> 的 <c>AddIdentityCookies</c> 註冊）；回呼端點再以 <c>IExternalAuthService</c> 讀出、
/// 對應到本地帳號並<strong>自簽我們的 JWT</strong>（不種 Identity 登入 cookie，與 passkey 一致）。預設 scheme 仍為 JWT bearer。
/// </para>
/// </summary>
public static class GoogleAuthenticationServiceCollectionExtensions
{
    public static IServiceCollection AddGoogleAuthentication(this IServiceCollection services, IConfiguration configuration)
    {
        var clientId = configuration["Authentication:Google:ClientId"];
        var clientSecret = configuration["Authentication:Google:ClientSecret"];

        // 兩者皆須設定才啟用；任一空白即跳過註冊（功能關閉）。
        if (string.IsNullOrWhiteSpace(clientId) || string.IsNullOrWhiteSpace(clientSecret))
        {
            return services;
        }

        // 接續 AddJwtAuthentication 既建立的 authentication（預設 scheme 維持 bearer），加上 Google scheme。
        services.AddAuthentication().AddGoogle(options =>
        {
            options.ClientId = clientId;
            options.ClientSecret = clientSecret;

            // 回呼後把外部身分簽進 Identity 的 external cookie，供 IExternalAuthService.ReadExternalLoginAsync 讀取。
            options.SignInScheme = IdentityConstants.ExternalScheme;

            // Google 預設不對應 email_verified；明確帶入（連結／建帳的安全前提，由 ReadExternalLoginAsync 解析）。
            options.ClaimActions.MapJsonKey("email_verified", "email_verified");

            // 不需保存 Google 的 access／refresh token（我們只取身分後自簽自家 JWT）。
            options.SaveTokens = false;

            // OAuth 中介層（/signin-google）回呼失敗——使用者拒絕同意、correlation/state cookie 遺失或過期、授權碼交換
            // 失敗——框架預設會 throw，冒泡成 HTTP 500。改為優雅導回我們的 callback（屆時無 external cookie → 回通用 401），
            // 與「外部登入失敗一律回通用未授權」一致，且不洩漏失敗原因（反列舉）。
            options.Events.OnRemoteFailure = context =>
            {
                context.Response.Redirect(ExternalAuthController.GoogleCallbackPath);
                context.HandleResponse();
                return Task.CompletedTask;
            };

            // 使用者在 Google 同意畫面按「拒絕」(access_denied) 也導回同一落地點（否則預設行為與其餘失敗不一致）。
            options.AccessDeniedPath = ExternalAuthController.GoogleCallbackPath;
        });

        return services;
    }
}
