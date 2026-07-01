using System.Collections.Concurrent;
using Microsoft.Extensions.DependencyInjection;

namespace AuthStarter.Application.Common.Messaging;

/// <summary>
/// 解析並呼叫請求對應的 <see cref="IRequestHandler{TRequest, TResponse}"/>。
/// 每個請求型別只會執行一次反射（封閉的包裝器會被快取），因此穩定狀態下的
/// 分派只需要一次字典查找加上一次虛擬呼叫——不會在每次呼叫時都進行反射。
/// </summary>
public sealed class Dispatcher(IServiceProvider provider) : ISender
{
    private static readonly ConcurrentDictionary<Type, HandlerInvoker> Invokers = new();

    public Task<TResponse> Send<TResponse>(IRequest<TResponse> request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var invoker = (HandlerInvoker<TResponse>)Invokers.GetOrAdd(
            request.GetType(),
            static requestType => (HandlerInvoker)Activator.CreateInstance(
                typeof(HandlerInvokerImpl<,>).MakeGenericType(requestType, typeof(TResponse)))!);

        return invoker.Invoke(request, provider, cancellationToken);
    }

    private abstract class HandlerInvoker;

    private abstract class HandlerInvoker<TResponse> : HandlerInvoker
    {
        public abstract Task<TResponse> Invoke(object request, IServiceProvider provider, CancellationToken cancellationToken);
    }

    private sealed class HandlerInvokerImpl<TRequest, TResponse> : HandlerInvoker<TResponse>
        where TRequest : IRequest<TResponse>
    {
        public override Task<TResponse> Invoke(object request, IServiceProvider provider, CancellationToken cancellationToken)
        {
            var handler = provider.GetRequiredService<IRequestHandler<TRequest, TResponse>>();
            return handler.Handle((TRequest)request, cancellationToken);
        }
    }
}
