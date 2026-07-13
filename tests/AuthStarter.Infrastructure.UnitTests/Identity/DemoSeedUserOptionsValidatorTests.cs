using AuthStarter.Infrastructure.Identity;

namespace AuthStarter.Infrastructure.UnitTests.Identity;

/// <summary>
/// DemoSeedUserOptionsValidator 的測試：驗證啟動期防線——Demo:SeedUser 啟用卻缺 Email／Password 即快速失敗；
/// 停用（預設）時不做任何要求，行為不變。密碼強度不在此驗（由 UserManager.CreateAsync 的 Identity 政策把關，
/// 失敗同樣使啟動快速失敗——見 DemoSeedUserExtensions）。
/// </summary>
public sealed class DemoSeedUserOptionsValidatorTests
{
    private static readonly DemoSeedUserOptionsValidator Validator = new();

    [Fact]
    public void Disabled_WithEmptyEmailAndPassword_Succeeds()
    {
        // 預設（停用）時 Email/Password 允許留空——複製 .env.example 的空佔位不得讓啟動失敗。
        var result = Validator.Validate(null, new DemoSeedUserOptions());

        Assert.True(result.Succeeded);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Enabled_WithMissingEmail_Fails(string email)
    {
        var options = new DemoSeedUserOptions { Enabled = true, Email = email, Password = "Correct-Horse-9-Battery" };

        var result = Validator.Validate(null, options);

        Assert.True(result.Failed);
        Assert.Contains("Demo:SeedUser:Email", result.FailureMessage);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Enabled_WithMissingPassword_Fails(string password)
    {
        var options = new DemoSeedUserOptions { Enabled = true, Email = "demo@example.com", Password = password };

        var result = Validator.Validate(null, options);

        Assert.True(result.Failed);
        Assert.Contains("Demo:SeedUser:Password", result.FailureMessage);
    }

    [Fact]
    public void Enabled_WithEmailAndPassword_Succeeds()
    {
        var options = new DemoSeedUserOptions
        {
            Enabled = true,
            Email = "demo@example.com",
            Password = "Correct-Horse-9-Battery",
        };

        var result = Validator.Validate(null, options);

        Assert.True(result.Succeeded);
    }
}
