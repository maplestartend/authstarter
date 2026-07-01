using System.Reflection;
using AuthStarter.Application.Common.Messaging;
using FluentValidation;
using Microsoft.Extensions.DependencyInjection;

namespace AuthStarter.Application;

/// <summary>
/// 註冊 Application 層：行程內的 dispatcher、此組件中的每個 request handler，以及
/// FluentValidation 驗證器（由 Api 的 <c>ValidationFilter</c> 在進入 handler 前手動執行）。
/// </summary>
public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddScoped<ISender, Dispatcher>();

        var assembly = Assembly.GetExecutingAssembly();
        AddImplementationsOf(services, assembly, typeof(IRequestHandler<,>));
        AddImplementationsOf(services, assembly, typeof(IValidator<>));

        return services;
    }

    /// <summary>註冊每個封閉指定 open-generic 介面的具體型別。</summary>
    private static void AddImplementationsOf(IServiceCollection services, Assembly assembly, Type openGenericInterface)
    {
        foreach (var type in assembly.GetTypes().Where(t => t is { IsAbstract: false, IsInterface: false }))
        {
            foreach (var @interface in type.GetInterfaces()
                         .Where(i => i.IsGenericType && i.GetGenericTypeDefinition() == openGenericInterface))
            {
                services.AddScoped(@interface, type);
            }
        }
    }
}
