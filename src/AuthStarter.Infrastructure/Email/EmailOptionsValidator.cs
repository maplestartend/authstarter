using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace AuthStarter.Infrastructure.Email;

/// <summary>
/// 啟動時驗證 <see cref="EmailOptions"/>：
/// <list type="number">
/// <item>當 <see cref="EmailProvider.Smtp"/> 時 SMTP 主機必填——讓「正式環境忘了設定 SMTP」在啟動時即快速失敗。</item>
/// <item><strong>非開發環境一律禁止 <see cref="EmailProvider.Logging"/></strong>——這是與設定無關的硬防線：
/// <see cref="LoggingEmailTransport"/> 會把含 token 的確認／重設連結寫進日誌，正式環境誤用形同把可重設密碼的
/// 機密外洩到日誌。即使有人誤設 <c>Email:Provider=Logging</c>，也會在啟動時即失敗，而非僅靠註解約束。</item>
/// <item>Smtp 時的 Port／TimeoutSeconds 範圍。DataAnnotations 只覆蓋<strong>頂層</strong>欄位（如 FromAddress）；
/// <c>ValidateDataAnnotations()</c> 不會遞迴進巢狀的 <see cref="SmtpOptions"/>，所以巢狀欄位的範圍規則放這裡。</item>
/// </list>
/// </summary>
internal sealed class EmailOptionsValidator(IHostEnvironment environment) : IValidateOptions<EmailOptions>
{
    public ValidateOptionsResult Validate(string? name, EmailOptions options)
    {
        if (!environment.IsDevelopment() && options.Provider == EmailProvider.Logging)
        {
            return ValidateOptionsResult.Fail(
                $"Email:Provider 'Logging' is only allowed in the Development environment "
                + $"(current environment: '{environment.EnvironmentName}'); it writes confirmation/reset "
                + "links (with tokens) to logs. Use 'Smtp' outside Development.");
        }

        if (options.PerRecipientCooldownSeconds is < 0 or > 3600)
        {
            return ValidateOptionsResult.Fail(
                "Email:PerRecipientCooldownSeconds must be between 0 and 3600 (0 disables the throttle).");
        }

        if (options.QueueCapacity is < 1 or > 10_000)
        {
            return ValidateOptionsResult.Fail(
                "Email:QueueCapacity must be between 1 and 10000.");
        }

        if (options.Provider == EmailProvider.Smtp)
        {
            if (string.IsNullOrWhiteSpace(options.Smtp.Host))
            {
                return ValidateOptionsResult.Fail(
                    "Email:Smtp:Host is required when Email:Provider is 'Smtp'.");
            }

            if (options.Smtp.Port is < 1 or > 65535)
            {
                return ValidateOptionsResult.Fail(
                    "Email:Smtp:Port must be between 1 and 65535.");
            }

            if (options.Smtp.TimeoutSeconds is < 1 or > 300)
            {
                return ValidateOptionsResult.Fail(
                    "Email:Smtp:TimeoutSeconds must be between 1 and 300.");
            }
        }

        return ValidateOptionsResult.Success;
    }
}

/// <summary>
/// 啟動時驗證 <see cref="AppOptions"/>：<see cref="AppOptions.PublicBaseUrl"/> 必須是絕對 URL
/// （否則組出來的確認／重設連結會是壞的）。
/// </summary>
internal sealed class AppOptionsValidator : IValidateOptions<AppOptions>
{
    public ValidateOptionsResult Validate(string? name, AppOptions options)
    {
        if (string.IsNullOrWhiteSpace(options.PublicBaseUrl)
            || !Uri.TryCreate(options.PublicBaseUrl, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            return ValidateOptionsResult.Fail(
                "App:PublicBaseUrl must be an absolute http(s) URL (e.g. https://app.example.com).");
        }

        return ValidateOptionsResult.Success;
    }
}
