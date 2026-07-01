using System.Buffers.Text;
using AuthStarter.Application.Common.Interfaces;
using ErrorOr;
using Microsoft.AspNetCore.Identity;

namespace AuthStarter.Infrastructure.Identity;

/// <summary>
/// <see cref="IPasskeyService"/> 的實作：把 .NET 10 ASP.NET Core Identity 內建的 passkey 支援
/// （<see cref="SignInManager{TUser}"/> 的 attestation/assertion + <see cref="UserManager{TUser}"/> 的 passkey 儲存）
/// 包進 Application 的 port。註冊為 Scoped。登入只用<strong>低階 assertion 驗證</strong>（不種 Identity 登入 cookie），
/// 由呼叫端據此自簽我們的 JWT。WebAuthn challenge 狀態由底層存在短命 Identity cookie（begin/complete 須同工作階段）。
/// </summary>
internal sealed class PasskeyService(
    SignInManager<AppUser> signInManager,
    UserManager<AppUser> userManager) : IPasskeyService
{
    private static readonly Error UserNotFound =
        Error.NotFound("passkey.user_not_found", "User not found.");
    private static readonly Error InvalidAttestation =
        Error.Validation("passkey.invalid_credential", "The passkey could not be registered.");
    private static readonly Error InvalidAssertion =
        Error.Unauthorized("passkey.invalid_assertion", "Passkey authentication failed.");
    private static readonly Error PasskeyNotFound =
        Error.NotFound("passkey.not_found", "Passkey not found.");
    private static readonly Error StoreFailed =
        Error.Failure("passkey.store_failed", "The passkey could not be saved.");

    public async Task<ErrorOr<string>> CreateRegistrationOptionsAsync(Guid userId, CancellationToken cancellationToken)
    {
        var user = await userManager.FindByIdAsync(userId.ToString());
        if (user is null)
        {
            return UserNotFound;
        }

        var email = await userManager.GetEmailAsync(user) ?? user.Id.ToString();
        return await signInManager.MakePasskeyCreationOptionsAsync(new PasskeyUserEntity
        {
            Id = user.Id.ToString(),
            Name = email,
            DisplayName = email,
        });
    }

    public async Task<ErrorOr<Success>> CompleteRegistrationAsync(
        Guid userId, string credentialJson, string? name, CancellationToken cancellationToken)
    {
        var user = await userManager.FindByIdAsync(userId.ToString());
        if (user is null)
        {
            return UserNotFound;
        }

        PasskeyAttestationResult attestation;
        try
        {
            attestation = await signInManager.PerformPasskeyAttestationAsync(credentialJson);
        }
        catch (InvalidOperationException)
        {
            // 無進行中的 passkey 註冊（challenge cookie 缺漏／過期／跨工作階段）→ 回通用驗證錯誤，而非未處理例外（500）。
            return InvalidAttestation;
        }
        catch (ArgumentException)
        {
            // credential JSON 缺漏／異常（防禦性；正常路徑已由 validator 擋下空值）。
            return InvalidAttestation;
        }

        if (!attestation.Succeeded || attestation.Passkey is null)
        {
            return InvalidAttestation;
        }

        var passkey = attestation.Passkey;
        if (!string.IsNullOrWhiteSpace(name))
        {
            passkey.Name = name;
        }

        var result = await userManager.AddOrUpdatePasskeyAsync(user, passkey);
        return result.Succeeded ? Result.Success : StoreFailed;
    }

    public async Task<string> CreateLoginOptionsAsync(string? email, CancellationToken cancellationToken)
    {
        // email 已知就帶入該使用者的 allow-credentials；否則 usernameless/discoverable。兩者皆回有效 options（反列舉）。
        var user = string.IsNullOrWhiteSpace(email) ? null : await userManager.FindByEmailAsync(email);
        return await signInManager.MakePasskeyRequestOptionsAsync(user);
    }

    public async Task<ErrorOr<Guid>> CompleteLoginAsync(string credentialJson, CancellationToken cancellationToken)
    {
        PasskeyAssertionResult<AppUser> assertion;
        try
        {
            assertion = await signInManager.PerformPasskeyAssertionAsync(credentialJson);
        }
        catch (InvalidOperationException)
        {
            // 無進行中的 passkey 登入（challenge cookie 缺漏／過期／跨工作階段）→ 回通用未授權，而非未處理例外（500）。
            return InvalidAssertion;
        }
        catch (ArgumentException)
        {
            // credential JSON 缺漏／異常（防禦性；正常路徑已由 validator 擋下空值）。
            return InvalidAssertion;
        }

        if (!assertion.Succeeded || assertion.User is null || assertion.Passkey is null)
        {
            return InvalidAssertion;
        }

        // 持久化更新後的 passkey（遞增 sign-count／flags，防重放）。若儲存失敗則視為登入失敗（fail-closed）回通用未授權，
        // 避免在 sign-count 尚未持久化的情況下放行，讓舊的 assertion 有機會被重放。
        var update = await userManager.AddOrUpdatePasskeyAsync(assertion.User, assertion.Passkey);
        return update.Succeeded ? assertion.User.Id : InvalidAssertion;
    }

    public async Task<IReadOnlyList<PasskeySummary>> ListAsync(Guid userId, CancellationToken cancellationToken)
    {
        var user = await userManager.FindByIdAsync(userId.ToString());
        if (user is null)
        {
            return [];
        }

        var passkeys = await userManager.GetPasskeysAsync(user);
        return [.. passkeys.Select(passkey => new PasskeySummary(
            Base64Url.EncodeToString(passkey.CredentialId),
            passkey.Name,
            passkey.CreatedAt,
            passkey.IsBackedUp))];
    }

    public async Task<ErrorOr<Success>> RenameAsync(
        Guid userId, string credentialId, string name, CancellationToken cancellationToken)
    {
        var user = await userManager.FindByIdAsync(userId.ToString());
        if (user is null)
        {
            return UserNotFound;
        }

        if (!TryDecodeCredentialId(credentialId, out var credentialIdBytes))
        {
            return PasskeyNotFound;
        }

        // 透過 GetPasskeysAsync 取回後比對 credentialId（避免相依特定 Find/Get 方法名），確認該 passkey 屬於此使用者。
        var passkeys = await userManager.GetPasskeysAsync(user);
        var passkey = passkeys.FirstOrDefault(p => p.CredentialId.AsSpan().SequenceEqual(credentialIdBytes));
        if (passkey is null)
        {
            return PasskeyNotFound;
        }

        passkey.Name = name;
        var result = await userManager.AddOrUpdatePasskeyAsync(user, passkey);
        return result.Succeeded ? Result.Success : StoreFailed;
    }

    public async Task<ErrorOr<Success>> RemoveAsync(Guid userId, string credentialId, CancellationToken cancellationToken)
    {
        var user = await userManager.FindByIdAsync(userId.ToString());
        if (user is null)
        {
            return UserNotFound;
        }

        // 無法解碼或不存在皆視為成功（冪等移除）。
        if (!TryDecodeCredentialId(credentialId, out var credentialIdBytes))
        {
            return Result.Success;
        }

        await userManager.RemovePasskeyAsync(user, credentialIdBytes);
        return Result.Success;
    }

    private static bool TryDecodeCredentialId(string credentialId, out byte[] bytes)
    {
        try
        {
            bytes = Base64Url.DecodeFromChars(credentialId);
            return true;
        }
        catch (FormatException)
        {
            bytes = [];
            return false;
        }
    }
}
