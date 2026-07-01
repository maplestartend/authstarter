namespace AuthStarter.Application.Common.Messaging;

/// <summary>
/// 用於標記會產生 <typeparamref name="TResponse"/> 的請求（命令或查詢）。
/// 由單一的 <see cref="IRequestHandler{TRequest, TResponse}"/> 處理。
/// </summary>
public interface IRequest<out TResponse>;
