using AuthStarter.Infrastructure.Email;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;

namespace AuthStarter.Infrastructure.UnitTests.Email;

/// <summary>
/// EmailOptionsValidator 的測試：驗證兩道啟動期防線——(1) 非開發環境一律禁止 Logging 傳輸器
/// （避免把含 token 的連結寫進日誌）；(2) Smtp 但缺 Host 即失敗。
/// </summary>
public sealed class EmailOptionsValidatorTests
{
    private sealed class FakeEnvironment(string environmentName) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = environmentName;
        public string ApplicationName { get; set; } = "AuthStarter.Tests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private static EmailOptionsValidator Validator(string environmentName) =>
        new(new FakeEnvironment(environmentName));

    [Fact]
    public void NonDevelopment_WithLoggingProvider_Fails()
    {
        var result = Validator("Production")
            .Validate(null, new EmailOptions { Provider = EmailProvider.Logging });

        Assert.True(result.Failed);
    }

    [Fact]
    public void Development_WithLoggingProvider_Succeeds()
    {
        var result = Validator("Development")
            .Validate(null, new EmailOptions { Provider = EmailProvider.Logging });

        Assert.True(result.Succeeded);
    }

    [Fact]
    public void Smtp_WithoutHost_Fails()
    {
        var options = new EmailOptions { Provider = EmailProvider.Smtp, Smtp = new SmtpOptions { Host = "" } };

        var result = Validator("Production").Validate(null, options);

        Assert.True(result.Failed);
    }

    [Fact]
    public void Smtp_WithHost_Succeeds()
    {
        var options = new EmailOptions
        {
            Provider = EmailProvider.Smtp,
            Smtp = new SmtpOptions { Host = "smtp.example.com" },
        };

        var result = Validator("Production").Validate(null, options);

        Assert.True(result.Succeeded);
    }
}
