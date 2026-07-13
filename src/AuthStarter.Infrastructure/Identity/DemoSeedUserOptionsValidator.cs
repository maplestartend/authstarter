using Microsoft.Extensions.Options;

namespace AuthStarter.Infrastructure.Identity;

/// <summary>
/// 在啟動時驗證 <see cref="DemoSeedUserOptions"/>（搭配 <c>ValidateOnStart</c>）：啟用卻缺 Email／Password
/// 即快速失敗，而不是等到 seed 執行時才以難以診斷的方式炸掉。停用時不做任何要求（預設行為不變）。
/// 與 <see cref="Email.EmailOptionsValidator"/> 採相同模式。密碼強度不在此重複 Identity 的政策——
/// 建立帳號時 <c>UserManager.CreateAsync</c> 會以同一份政策把關，失敗同樣使啟動快速失敗。
/// </summary>
internal sealed class DemoSeedUserOptionsValidator : IValidateOptions<DemoSeedUserOptions>
{
    public ValidateOptionsResult Validate(string? name, DemoSeedUserOptions options)
    {
        if (!options.Enabled)
        {
            return ValidateOptionsResult.Success;
        }

        if (string.IsNullOrWhiteSpace(options.Email))
        {
            return ValidateOptionsResult.Fail(
                "Demo:SeedUser:Email is required when Demo:SeedUser:Enabled is true.");
        }

        if (string.IsNullOrWhiteSpace(options.Password))
        {
            return ValidateOptionsResult.Fail(
                "Demo:SeedUser:Password is required when Demo:SeedUser:Enabled is true.");
        }

        return ValidateOptionsResult.Success;
    }
}
