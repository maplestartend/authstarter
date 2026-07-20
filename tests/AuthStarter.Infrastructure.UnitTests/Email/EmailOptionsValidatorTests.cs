using AuthStarter.Infrastructure.Email;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;

namespace AuthStarter.Infrastructure.UnitTests.Email;

/// <summary>
/// EmailOptionsValidator 的測試：驗證三道啟動期防線——(1) 非開發環境一律禁止 Logging 傳輸器
/// （避免把含 token 的連結寫進日誌）；(2) Smtp 但缺 Host 即失敗；(3) Smtp 時 Port／TimeoutSeconds
/// 超出範圍即失敗（巢狀物件不受 ValidateDataAnnotations 覆蓋，範圍規則在 validator 裡）。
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

    // 注意：OptionsBuilder.ValidateDataAnnotations() 不會遞迴驗證巢狀物件，
    // 所以 SmtpOptions 的欄位範圍必須由本 validator 把關（放屬性上的 [Range] 不會生效）。

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(65536)]
    public void Smtp_WithPortOutOfRange_Fails(int port)
    {
        var options = new EmailOptions
        {
            Provider = EmailProvider.Smtp,
            Smtp = new SmtpOptions { Host = "smtp.example.com", Port = port },
        };

        var result = Validator("Production").Validate(null, options);

        Assert.True(result.Failed);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    [InlineData(301)]
    public void Smtp_WithTimeoutSecondsOutOfRange_Fails(int timeoutSeconds)
    {
        var options = new EmailOptions
        {
            Provider = EmailProvider.Smtp,
            Smtp = new SmtpOptions { Host = "smtp.example.com", TimeoutSeconds = timeoutSeconds },
        };

        var result = Validator("Production").Validate(null, options);

        Assert.True(result.Failed);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(3601)]
    public void CooldownOutOfRange_Fails(int cooldownSeconds)
    {
        var options = new EmailOptions
        {
            Provider = EmailProvider.Smtp,
            Smtp = new SmtpOptions { Host = "smtp.example.com" },
            PerRecipientCooldownSeconds = cooldownSeconds,
        };

        Assert.True(Validator("Production").Validate(null, options).Failed);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(10_001)]
    public void QueueCapacityOutOfRange_Fails(int capacity)
    {
        var options = new EmailOptions
        {
            Provider = EmailProvider.Smtp,
            Smtp = new SmtpOptions { Host = "smtp.example.com" },
            QueueCapacity = capacity,
        };

        Assert.True(Validator("Production").Validate(null, options).Failed);
    }

    [Fact]
    public void Smtp_DefaultPortAndTimeout_Succeed()
    {
        var options = new EmailOptions
        {
            Provider = EmailProvider.Smtp,
            Smtp = new SmtpOptions { Host = "smtp.example.com" },
        };

        Assert.Equal(10, options.Smtp.TimeoutSeconds);
        Assert.True(Validator("Production").Validate(null, options).Succeeded);
    }
}
