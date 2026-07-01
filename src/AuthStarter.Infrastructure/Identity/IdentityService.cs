using System.Buffers.Text;
using System.Text;
using AuthStarter.Application.Common.Interfaces;
using ErrorOr;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace AuthStarter.Infrastructure.Identity;

/// <summary>
/// <see cref="IIdentityService"/> 的實作：把 ASP.NET Core Identity 的 <see cref="UserManager{TUser}"/> 包進
/// Application 的 port，讓 <c>Microsoft.AspNetCore.Identity</c> 不滲入 Application 層。負責建立帳號、
/// 驗證登入憑證（尊重帳號鎖定、透明重雜湊、防 timing 列舉）與查詢角色。註冊為 Scoped（相依於 scoped 的
/// <see cref="UserManager{TUser}"/>）。密碼以 AddCrypto 註冊的 Argon2id <see cref="IPasswordHasher{TUser}"/> 雜湊。
/// </summary>
/// <remarks>
/// 註：<c>UserManager&lt;TUser&gt;</c> 的這些 async 方法<em>沒有</em>接受 <see cref="CancellationToken"/> 的多載
/// （框架限制），因此本服務無法把 port 傳入的 token 透傳到底層 DB 呼叫；token 維持在簽章上以符合介面契約。
/// </remarks>
internal sealed class IdentityService(
    UserManager<AppUser> userManager,
    IPasswordHasher<AppUser> passwordHasher) : IIdentityService
{
    // 通用的登入失敗錯誤：帳號不存在／密碼錯／已鎖定都回傳「相同」訊息，不洩漏失敗原因（防帳號列舉）。
    private static readonly Error InvalidCredentials =
        Error.Unauthorized("auth.invalid_credentials", "Invalid email or password.");

    // 信箱確認／密碼重設失敗時的通用錯誤：不區分「帳號不存在」與「token 無效／過期」，避免列舉。
    private static readonly Error InvalidConfirmationToken =
        Error.Validation("auth.invalid_confirmation_token", "The confirmation link is invalid or has expired.");

    private static readonly Error InvalidResetToken =
        Error.Validation("auth.invalid_reset_token", "The password reset link is invalid or has expired.");

    // 用來等化回應時間的虛設雜湊：對它做一次密碼驗證，讓「帳號不存在／已鎖定」也付出一次 Argon2id 成本，
    // 緩解攻擊者藉回應時間差判斷某信箱是否存在。首次使用時計算並以 static 快取；冷啟動並發下極少數情況可能
    // 重算（引用寫入為原子，無撕裂值、無正確性影響），故不額外加鎖。
    private static string? _dummyHash;

    public async Task<ErrorOr<Guid>> RegisterAsync(string email, string password, CancellationToken cancellationToken)
    {
        var user = new AppUser { UserName = email, Email = email };

        IdentityResult result;
        try
        {
            result = await userManager.CreateAsync(user, password);
        }
        catch (DbUpdateException exception) when (IsUniqueViolation(exception))
        {
            // 並發競態：兩個請求同時通過 UserValidator 的「非原子」唯一性檢查後，第二筆寫入會撞上
            // NormalizedEmail 的 DB 唯一索引而拋出。把它與「循序重複」一視同仁映射為通用的 duplicate_email，
            // 讓敗者一樣得到 200 通用回應（而非 500），維持反列舉等化、避免 5xx 噪音。
            return Error.Conflict("identity.duplicate_email", "An account with this email already exists.");
        }

        if (result.Succeeded)
        {
            return user.Id;
        }

        // 信箱重複 → 特定的 Conflict；呼叫端（RegisterCommandHandler）會把它轉成與成功相同的通用回應以防列舉。
        if (result.Errors.Any(error => error.Code is "DuplicateUserName" or "DuplicateEmail"))
        {
            return Error.Conflict("identity.duplicate_email", "An account with this email already exists.");
        }

        // 其餘（主要是密碼複雜度不符）→ 驗證錯誤，可安全回報（與帳號是否存在無關）。
        return result.Errors
            .Select(error => Error.Validation($"identity.{error.Code}", error.Description))
            .ToList();
    }

    public async Task<ErrorOr<AuthenticatedUser>> ValidateCredentialsAsync(
        string email, string password, CancellationToken cancellationToken)
    {
        var user = await userManager.FindByEmailAsync(email);
        if (user is null)
        {
            // 帳號不存在：仍做一次等量的雜湊驗證以等化時間，再回傳通用錯誤（不洩漏帳號是否存在）。
            VerifyDummyForTiming(password);
            return InvalidCredentials;
        }

        // 尊重帳號鎖定：已鎖定即拒絕（同樣回通用錯誤，不洩漏「此帳號存在但被鎖」）。
        // 鎖定分支同樣跑一次虛設雜湊，使其耗時與 not-found／wrong-password 對齊，避免「已鎖定」回應較快而洩漏帳號存在。
        if (await userManager.IsLockedOutAsync(user))
        {
            VerifyDummyForTiming(password);
            return InvalidCredentials;
        }

        // 以自訂 Argon2id 雜湊器驗證；成本不足時 UserManager 會透明地重雜湊並更新儲存值。
        if (!await userManager.CheckPasswordAsync(user, password))
        {
            await userManager.AccessFailedAsync(user); // 累計失敗次數，達門檻即鎖定一段時間
            return InvalidCredentials;
        }

        // 信箱未確認：即使密碼正確也拒絕（RequireConfirmedEmail=true）。回<em>相同的通用</em>未授權，
        // 不洩漏「帳號存在且密碼正確但未確認」。此檢查置於密碼驗證之後，因此只有持有正確密碼者才可能觸發；
        // 復原路徑為「重寄確認信」端點（一律回通用成功）。不呼叫 AccessFailedAsync（這不是憑證失敗）。
        if (!await userManager.IsEmailConfirmedAsync(user))
        {
            return InvalidCredentials;
        }

        // 登入成功：把先前累積的失敗次數歸零（僅在有累積時才寫入，避免每次成功登入都多一次 DB 更新）。
        if (await userManager.GetAccessFailedCountAsync(user) > 0)
        {
            await userManager.ResetAccessFailedCountAsync(user);
        }

        var roles = await userManager.GetRolesAsync(user);
        return new AuthenticatedUser(user.Id, [.. roles]);
    }

    public async Task<IReadOnlyList<string>> GetRolesAsync(Guid userId, CancellationToken cancellationToken)
    {
        var user = await userManager.FindByIdAsync(userId.ToString());
        if (user is null)
        {
            return [];
        }

        var roles = await userManager.GetRolesAsync(user);
        return [.. roles];
    }

    public async Task<EmailConfirmationTicket?> CreateEmailConfirmationTokenAsync(
        string email, CancellationToken cancellationToken)
    {
        var user = await userManager.FindByEmailAsync(email);

        // 找不到帳號或信箱已確認 → null（呼叫端一律回通用訊息，不洩漏帳號狀態）。
        if (user is null || await userManager.IsEmailConfirmedAsync(user))
        {
            return null;
        }

        var rawToken = await userManager.GenerateEmailConfirmationTokenAsync(user);
        return new EmailConfirmationTicket(user.Id, user.Email!, EncodeToken(rawToken));
    }

    public async Task<ErrorOr<Success>> ConfirmEmailAsync(Guid userId, string token, CancellationToken cancellationToken)
    {
        var user = await userManager.FindByIdAsync(userId.ToString());
        if (user is null || !TryDecodeToken(token, out var rawToken))
        {
            return InvalidConfirmationToken;
        }

        var result = await userManager.ConfirmEmailAsync(user, rawToken);
        return result.Succeeded ? Result.Success : InvalidConfirmationToken;
    }

    public async Task<PasswordResetTicket?> CreatePasswordResetTokenAsync(
        string email, CancellationToken cancellationToken)
    {
        var user = await userManager.FindByEmailAsync(email);

        // 找不到帳號或信箱尚未確認 → null（不寄重設信到未驗證的信箱；呼叫端回通用訊息）。
        if (user is null || !await userManager.IsEmailConfirmedAsync(user))
        {
            return null;
        }

        var rawToken = await userManager.GeneratePasswordResetTokenAsync(user);
        return new PasswordResetTicket(user.Id, user.Email!, EncodeToken(rawToken));
    }

    public async Task<ErrorOr<Guid>> ResetPasswordAsync(
        string email, string token, string newPassword, CancellationToken cancellationToken)
    {
        var user = await userManager.FindByEmailAsync(email);
        if (user is null || !TryDecodeToken(token, out var rawToken))
        {
            return InvalidResetToken;
        }

        var result = await userManager.ResetPasswordAsync(user, rawToken, newPassword);
        if (result.Succeeded)
        {
            // 密碼重設是帳號疑似遭盜用後的官方復原路徑，必須一併解除 lockout——否則被鎖定的帳號即使重設成功，
            // 在鎖定窗內仍會被 ValidateCredentialsAsync 的 IsLockedOutAsync 提早擋下（「重設了卻還是進不去」）。
            // 持有有效重設 token 已等同通過信箱持有權驗證，安全地解鎖是合理的。Identity 的 ResetPasswordAsync
            // 本身不會重置失敗計數或結束鎖定窗，需由呼叫端處理。
            if (await userManager.GetAccessFailedCountAsync(user) > 0)
            {
                await userManager.ResetAccessFailedCountAsync(user);
            }

            if (await userManager.GetLockoutEndDateAsync(user) is not null)
            {
                await userManager.SetLockoutEndDateAsync(user, null);
            }

            return user.Id;
        }

        // token 無效／過期 → 通用錯誤（不洩漏帳號存在與否）。其餘（密碼複雜度不符）→ 驗證錯誤可安全回報
        // （此時請求者已通過 token 驗證，帳號歸屬已確立）。
        if (result.Errors.Any(error => error.Code == "InvalidToken"))
        {
            return InvalidResetToken;
        }

        return result.Errors
            .Select(error => Error.Validation($"identity.{error.Code}", error.Description))
            .ToList();
    }

    // 把 Identity 產生的 token（含非 URL-safe 字元）編碼為 base64url，使其能安全放進信件連結的查詢字串；
    // 確認／重設時再以 TryDecodeToken 還原。編解碼成對且都在本服務內，Application 只把 token 當不透明字串。
    private static string EncodeToken(string token) =>
        Base64Url.EncodeToString(Encoding.UTF8.GetBytes(token));

    private static bool TryDecodeToken(string encoded, out string token)
    {
        try
        {
            token = Encoding.UTF8.GetString(Base64Url.DecodeFromChars(encoded));
            return true;
        }
        catch (FormatException)
        {
            // 格式不正確的 token（非 base64url）→ 視為無效，由呼叫端回通用錯誤。
            token = string.Empty;
            return false;
        }
    }

    /// <summary>
    /// 對固定的虛設雜湊做一次密碼驗證，純粹為了消耗與真實驗證相當的時間。回傳值刻意忽略。
    /// <para>
    /// 此舉等化的是<em>主導成本</em>（Argon2id，數十至上百毫秒）。仍有兩項可忽略的殘留時間差：
    /// (1) wrong-password 路徑會多一次 <c>AccessFailedAsync</c> 的 DB 寫入；
    /// (2) 既有帳號若以較舊（較弱）參數雜湊、尚未重雜湊，其驗證會比用目前參數的虛設雜湊略快。
    /// 兩者相對於 Argon2 成本與網路抖動都極小，且認證端點已受 per-IP 限流，難以被穩定取樣利用。
    /// </para>
    /// </summary>
    private void VerifyDummyForTiming(string password)
    {
        var dummy = _dummyHash ??= passwordHasher.HashPassword(new AppUser(), "timing-equalization-placeholder");
        _ = passwordHasher.VerifyHashedPassword(new AppUser(), dummy, password);
    }

    // 判斷例外鏈中是否為 PostgreSQL 的唯一性違反（SqlState 23505）——用於把並發註冊撞上唯一索引的情形，
    // 與循序重複一視同仁地映射為通用的 duplicate_email。
    private static bool IsUniqueViolation(DbUpdateException exception) =>
        exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation };
}
