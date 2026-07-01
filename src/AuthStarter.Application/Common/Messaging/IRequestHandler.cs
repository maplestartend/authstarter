namespace AuthStarter.Application.Common.Messaging;

/// <summary>
/// 處理單一 <typeparamref name="TRequest"/> 並回傳 <typeparamref name="TResponse"/>。
/// 每個請求類型對應一個 handler，由 <see cref="Dispatcher"/> 從 DI 解析取得。
/// </summary>
public interface IRequestHandler<in TRequest, TResponse>
    where TRequest : IRequest<TResponse>
{
    Task<TResponse> Handle(TRequest request, CancellationToken cancellationToken);
}
