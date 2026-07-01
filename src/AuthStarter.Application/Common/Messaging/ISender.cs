namespace AuthStarter.Application.Common.Messaging;

/// <summary>
/// 將請求送往其對應的 handler。這是 MediatR 的 <c>ISender</c> 的精簡版、行程內替代品
/// （MediatR 已於 2025 年轉為商業授權 — 請參閱 README）。會被注入至 controller 中。
/// </summary>
public interface ISender
{
    Task<TResponse> Send<TResponse>(IRequest<TResponse> request, CancellationToken cancellationToken = default);
}
