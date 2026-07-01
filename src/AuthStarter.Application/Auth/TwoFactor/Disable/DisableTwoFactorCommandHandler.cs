using AuthStarter.Application.Common.Interfaces;
using AuthStarter.Application.Common.Messaging;
using ErrorOr;

namespace AuthStarter.Application.Auth.TwoFactor.Disable;

/// <summary>
/// 委派 <see cref="ITwoFactorService.DisableAsync"/> 停用 2FA（需有效第二因素 code；原本未啟用則冪等成功——
/// 但 API 仍要求帶非空 code，驗證器會在邊界擋下空值）。
/// </summary>
internal sealed class DisableTwoFactorCommandHandler(ITwoFactorService twoFactorService)
    : IRequestHandler<DisableTwoFactorCommand, ErrorOr<Success>>
{
    public Task<ErrorOr<Success>> Handle(DisableTwoFactorCommand request, CancellationToken cancellationToken) =>
        twoFactorService.DisableAsync(request.UserId, request.Code, cancellationToken);
}
