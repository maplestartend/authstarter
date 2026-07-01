using AuthStarter.Application.Common.Interfaces;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace AuthStarter.Infrastructure.Email;

/// <summary>
/// 註冊郵件相關服務：繫結並驗證 <see cref="AppOptions"/> 與 <see cref="EmailOptions"/>（啟動時快速失敗）、
/// 依 <c>Email:Provider</c> 選擇底層傳輸器（dev=<see cref="LoggingEmailTransport"/> / prod=<see cref="SmtpEmailTransport"/>），
/// 以及對 Application 公開的 <see cref="IAccountEmailSender"/>。皆為無狀態 Singleton。
/// </summary>
internal static class EmailServiceCollectionExtensions
{
    public static IServiceCollection AddEmail(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<AppOptions>()
            .Bind(configuration.GetSection(AppOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IValidateOptions<AppOptions>, AppOptionsValidator>());

        var emailSection = configuration.GetSection(EmailOptions.SectionName);
        services.AddOptions<EmailOptions>()
            .Bind(emailSection)
            .ValidateDataAnnotations()
            .ValidateOnStart();
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IValidateOptions<EmailOptions>, EmailOptionsValidator>());

        // 在組合期就決定傳輸器（設定值在此已可讀；正式環境預設 Smtp，開發環境覆寫為 Logging）。
        var provider = emailSection.GetValue("Provider", EmailProvider.Smtp);
        if (provider == EmailProvider.Smtp)
        {
            services.AddSingleton<IEmailTransport, SmtpEmailTransport>();
        }
        else
        {
            services.AddSingleton<IEmailTransport, LoggingEmailTransport>();
        }

        services.AddSingleton<IAccountEmailSender, AccountEmailSender>();

        return services;
    }
}
