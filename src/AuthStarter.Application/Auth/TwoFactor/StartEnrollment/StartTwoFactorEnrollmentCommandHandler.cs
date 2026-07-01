using AuthStarter.Application.Common.Interfaces;
using AuthStarter.Application.Common.Messaging;
using ErrorOr;

namespace AuthStarter.Application.Auth.TwoFactor.StartEnrollment;

/// <summary>委派 <see cref="ITwoFactorService.StartEnrollmentAsync"/> 產生共享密鑰與 otpauth URI。</summary>
internal sealed class StartTwoFactorEnrollmentCommandHandler(ITwoFactorService twoFactorService)
    : IRequestHandler<StartTwoFactorEnrollmentCommand, ErrorOr<TwoFactorEnrollment>>
{
    public Task<ErrorOr<TwoFactorEnrollment>> Handle(
        StartTwoFactorEnrollmentCommand request, CancellationToken cancellationToken) =>
        twoFactorService.StartEnrollmentAsync(request.UserId, cancellationToken);
}
