using System.Security.Claims;
using AuthStarter.Application.Common.Interfaces;
using ErrorOr;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace AuthStarter.Infrastructure.Identity;

/// <summary>
/// <see cref="IExternalAuthService"/> 的實作：把外部身分提供者（OIDC／OAuth，例如 Google）的登入收尾包進 Application 的
/// port。負責 (1) 從目前請求讀出 OAuth 回呼暫存於外部 cookie 的身分（包 <see cref="SignInManager{TUser}"/>），與
/// (2) 把該外部身分對應到本地帳號（find-or-create + 連結，包 <see cref="UserManager{TUser}"/>）。註冊為 Scoped
/// （相依 scoped 的 manager）。<strong>不種 Identity 登入 cookie</strong>——驗證後由 handler 自簽我們的 JWT（與 passkey 一致）。
/// </summary>
internal sealed class ExternalAuthService(
    SignInManager<AppUser> signInManager,
    UserManager<AppUser> userManager) : IExternalAuthService
{
    // 信箱未經 IdP 驗證 → 拒絕連結／建帳（封死「用未驗證信箱劫持他人帳號」）。非帳號列舉風險（針對的是呼叫者自己的外部帳號）。
    private static readonly Error EmailNotVerified = Error.Unauthorized(
        "external_login.email_not_verified",
        "Your external account's email address must be verified before you can sign in this way.");

    // 不預期的連結／建帳失敗（例如自訂 UserValidator 對無密碼帳號回非 Duplicate 的錯誤）。可重試的通用衝突，避免外溢 5xx。
    private static readonly Error LinkFailed = Error.Conflict(
        "external_login.link_failed", "Could not complete external sign-in. Please try again.");

    // 連結時撞上 AspNetUsers 列的樂觀並發衝突（ConcurrencyStamp 不符 → 交易回滾、login 未寫入）。短暫、可重試
    // （重試整個外部登入＝新請求／新 scope，通常即成功），與「已被搶先連結」是不同情境，須分辨以免誤報。
    private static readonly Error TransientConflict = Error.Conflict(
        "external_login.conflict", "External sign-in hit a concurrent update. Please try again.");

    public async Task<ExternalLoginDescriptor?> ReadExternalLoginAsync(CancellationToken cancellationToken)
    {
        // 讀取 OAuth 回呼後暫存於 IdentityConstants.ExternalScheme cookie 的外部身分；無進行中流程則回 null。
        var info = await signInManager.GetExternalLoginInfoAsync();
        if (info is null)
        {
            return null;
        }

        var email = info.Principal.FindFirstValue(ClaimTypes.Email);
        // email_verified 由 Google handler 透過 ClaimActions 對應為字串 claim（"true"/"false"）。缺漏或無法解析→視為未驗證。
        var emailVerified = bool.TryParse(info.Principal.FindFirstValue("email_verified"), out var verified) && verified;
        var displayName = info.Principal.FindFirstValue(ClaimTypes.Name);

        // 讀畢即清掉短命的外部 cookie（best-effort），避免殘留於後續請求。
        await signInManager.Context.SignOutAsync(IdentityConstants.ExternalScheme);

        return new ExternalLoginDescriptor(info.LoginProvider, info.ProviderKey, email, emailVerified, displayName);
    }

    public async Task<ErrorOr<AuthenticatedUser>> FindOrCreateAsync(
        ExternalLoginDescriptor descriptor, CancellationToken cancellationToken)
    {
        // 安全要求：只有 IdP 回報信箱已驗證才允許連結或建帳。
        if (string.IsNullOrWhiteSpace(descriptor.Email) || !descriptor.EmailVerified)
        {
            return EmailNotVerified;
        }

        // 1) 已連結過的外部登入 → 回訪使用者，直接回傳。
        var user = await userManager.FindByLoginAsync(descriptor.Provider, descriptor.ProviderKey);
        if (user is not null)
        {
            return await ToAuthenticatedUserAsync(user);
        }

        // 2) 以信箱找既有本地帳號 → 連結此外部登入。
        // 信箱已由 IdP 驗證持有權，故允許連結並把本地帳號標記為已確認（見 LinkLoginAsync 對殘留風險的說明）。
        user = await userManager.FindByEmailAsync(descriptor.Email);
        if (user is not null)
        {
            return await LinkLoginAsync(user, descriptor);
        }

        // 3) 全新使用者 → 建帳（無密碼、信箱標記已確認）+ 連結外部登入。
        return await CreateAndLinkAsync(descriptor);
    }

    private async Task<ErrorOr<AuthenticatedUser>> CreateAndLinkAsync(ExternalLoginDescriptor descriptor)
    {
        var user = new AppUser
        {
            UserName = descriptor.Email,
            Email = descriptor.Email,
            EmailConfirmed = true, // 外部 IdP 已驗證信箱持有權
        };

        IdentityResult createResult;
        try
        {
            // 無密碼建帳：外部登入帳號；使用者日後可走「忘記密碼」流程設定本地密碼。
            createResult = await userManager.CreateAsync(user);
        }
        catch (DbUpdateException exception) when (IsUniqueViolation(exception))
        {
            // 並發：另一請求已用同一信箱搶先建帳，撞上 NormalizedEmail 唯一索引。重新查詢以收斂到同一使用者。
            return await ResolveConcurrentAsync(descriptor);
        }

        if (!createResult.Succeeded)
        {
            // UserValidator 的非原子唯一性檢查也可能先回 Duplicate*（非例外路徑）→ 同樣重查收斂。
            if (createResult.Errors.Any(error => error.Code is "DuplicateUserName" or "DuplicateEmail"))
            {
                return await ResolveConcurrentAsync(descriptor);
            }

            // 其餘不預期（無密碼建帳不涉密碼複雜度）。
            return LinkFailed;
        }

        return await LinkLoginAsync(user, descriptor);
    }

    // 建帳競態後的收斂：贏家可能已連結（以 login 查回），否則以信箱查回再連結。
    private async Task<ErrorOr<AuthenticatedUser>> ResolveConcurrentAsync(ExternalLoginDescriptor descriptor)
    {
        var byLogin = await userManager.FindByLoginAsync(descriptor.Provider, descriptor.ProviderKey);
        if (byLogin is not null)
        {
            return await ToAuthenticatedUserAsync(byLogin);
        }

        var byEmail = await userManager.FindByEmailAsync(descriptor.Email!);
        if (byEmail is not null)
        {
            return await LinkLoginAsync(byEmail, descriptor);
        }

        return LinkFailed;
    }

    // 對某使用者連結外部登入（race-tolerant），並確保信箱標記為已確認。
    private async Task<ErrorOr<AuthenticatedUser>> LinkLoginAsync(AppUser user, ExternalLoginDescriptor descriptor)
    {
        var login = new UserLoginInfo(descriptor.Provider, descriptor.ProviderKey, descriptor.Provider);

        IdentityResult addResult;
        try
        {
            addResult = await userManager.AddLoginAsync(user, login);
        }
        catch (DbUpdateException exception) when (IsUniqueViolation(exception))
        {
            // 並發插入撞上 AspNetUserLogins 主鍵 (LoginProvider, ProviderKey)：此外部登入已被搶先連結 → 重查收斂。
            return await ResolveLinkedAsync(descriptor);
        }

        if (addResult.Succeeded)
        {
            return await EnsureEmailConfirmedAsync(user);
        }

        // AddLoginAsync 回 !Succeeded 須分辨兩種來源：
        // (a) 此外部登入確已關聯（前置 FindByLoginAsync 命中，回 LoginAlreadyAssociated）→ 重查必能找到 → 收斂。
        // (b) ConcurrencyFailure：AddLoginAsync 會在同一交易內對 AspNetUsers 列下帶舊 ConcurrencyStamp 的 UPDATE；
        //     若該 user 列被另一並發操作改過（同帳號另一條外部登入、或 lockout／2FA 計數更新），整筆交易回滾、login
        //     列「未寫入」。此為短暫的樂觀並發衝突，<em>非</em>「已連結」——重查 (provider, key) 會查不到。
        var linked = await userManager.FindByLoginAsync(descriptor.Provider, descriptor.ProviderKey);
        if (linked is not null)
        {
            return await EnsureEmailConfirmedAsync(linked); // (a) 確已被連結 → 收斂
        }

        // (b) 連結未落地的短暫衝突 → 回可重試的衝突（重試整個外部登入＝新請求／新 scope，通常即成功）。
        return TransientConflict;
    }

    private async Task<ErrorOr<AuthenticatedUser>> ResolveLinkedAsync(ExternalLoginDescriptor descriptor)
    {
        var linked = await userManager.FindByLoginAsync(descriptor.Provider, descriptor.ProviderKey);
        return linked is not null ? await EnsureEmailConfirmedAsync(linked) : LinkFailed;
    }

    // 信箱已由 IdP 驗證持有權 → 標記本地帳號為已確認（讓後續密碼登入也通過 RequireConfirmedEmail）。
    // 殘留風險：若此本地帳號是攻擊者預先以受害者信箱「未確認」註冊並設了密碼，連結後雙方共用同一帳號。緩解：真正
    // 的擁有者（即以外部 IdP 完成驗證者）隨後變更／重設密碼即可驅逐攻擊者設定的密碼（見 README 安全說明）。
    private async Task<ErrorOr<AuthenticatedUser>> EnsureEmailConfirmedAsync(AppUser user)
    {
        if (!user.EmailConfirmed)
        {
            user.EmailConfirmed = true;
            await userManager.UpdateAsync(user);
        }

        return await ToAuthenticatedUserAsync(user);
    }

    private async Task<AuthenticatedUser> ToAuthenticatedUserAsync(AppUser user) =>
        new(user.Id, [.. await userManager.GetRolesAsync(user)]);

    // 判斷例外鏈中是否為 PostgreSQL 的唯一性違反（SqlState 23505）——用於把並發建帳／連結撞上唯一約束的情形
    // 與循序重複一視同仁地以「重新查詢」收斂，而非外溢為 5xx。
    private static bool IsUniqueViolation(DbUpdateException exception) =>
        exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation };
}
