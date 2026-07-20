using AuthStarter.Application.Common.Interfaces;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace AuthStarter.Infrastructure.Email;

/// <summary>
/// 註冊郵件相關服務：繫結並驗證 <see cref="AppOptions"/> 與 <see cref="EmailOptions"/>（啟動時快速失敗）、
/// 依 <c>Email:Provider</c> 選擇底層傳輸器（dev=<see cref="LoggingEmailTransport"/> / prod=<see cref="SmtpEmailTransport"/>），
/// 以及整條寄信管線（sender → 冷卻 → 佇列 → 背景 dispatcher）。皆為 Singleton；其中
/// <see cref="EmailSendThrottle"/>（冷卻時間戳）與 <see cref="ChannelEmailQueue"/>（Channel）為有狀態。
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

        // 寄信管線：AccountEmailSender →（per-收件者冷卻）→ 有界佇列 → 背景 dispatcher → transport。
        services.AddSingleton<EmailSendThrottle>();
        services.AddSingleton<IEmailQueue, ChannelEmailQueue>();
        services.AddHostedService<EmailDispatcherService>();
        services.AddSingleton<IAccountEmailSender, AccountEmailSender>();

        return services;
    }
}
