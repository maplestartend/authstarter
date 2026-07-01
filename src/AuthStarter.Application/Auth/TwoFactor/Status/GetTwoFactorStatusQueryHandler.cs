using AuthStarter.Application.Common.Interfaces;
using AuthStarter.Application.Common.Messaging;
using ErrorOr;

namespace AuthStarter.Application.Auth.TwoFactor.Status;

/// <summary>委派 <see cref="ITwoFactorService.GetStatusAsync"/> 回傳 2FA 狀態。</summary>
internal sealed class GetTwoFactorStatusQueryHandler(ITwoFactorService twoFactorService)
    : IRequestHandler<GetTwoFactorStatusQuery, ErrorOr<TwoFactorStatus>>
{
    public Task<ErrorOr<TwoFactorStatus>> Handle(GetTwoFactorStatusQuery request, CancellationToken cancellationToken) =>
        twoFactorService.GetStatusAsync(request.UserId, cancellationToken);
}
