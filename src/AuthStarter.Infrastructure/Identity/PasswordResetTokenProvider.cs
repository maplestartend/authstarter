using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace AuthStarter.Infrastructure.Identity;

/// <summary>
/// 短命密碼重設 token provider 的專屬選項。繼承預設選項，目的只是綁定一組<em>獨立</em>的
/// <see cref="DataProtectionTokenProviderOptions.TokenLifespan"/>，讓密碼重設 token 比信箱確認 token 更短命。
/// </summary>
public sealed class PasswordResetTokenProviderOptions : DataProtectionTokenProviderOptions;

/// <summary>
/// 密碼重設專用的 DataProtector token provider。機制與 Identity 預設的
/// <see cref="DataProtectorTokenProvider{TUser}"/> 相同，但綁定<see cref="PasswordResetTokenProviderOptions"/>
/// 以套用較短的 <see cref="DataProtectionTokenProviderOptions.TokenLifespan"/>（縮小重設 token 被竊用的時間窗）。
/// </summary>
public sealed class PasswordResetTokenProvider<TUser>(
    IDataProtectionProvider dataProtectionProvider,
    IOptions<PasswordResetTokenProviderOptions> options,
    ILogger<DataProtectorTokenProvider<TUser>> logger)
    : DataProtectorTokenProvider<TUser>(dataProtectionProvider, options, logger)
    where TUser : class
{
    /// <summary>在 <c>IdentityOptions.Tokens.PasswordResetTokenProvider</c> 與 <c>AddTokenProvider</c> 註冊時使用的名稱。</summary>
    public const string ProviderName = "AuthStarterPasswordReset";
}
