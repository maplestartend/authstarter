using AuthStarter.Application.Auth.TwoFactor.Common;
using AuthStarter.Application.Common.Interfaces;
using AuthStarter.Application.Common.Messaging;
using ErrorOr;

namespace AuthStarter.Application.Auth.TwoFactor.ConfirmEnrollment;

/// <summary>委派 <see cref="ITwoFactorService.ConfirmEnrollmentAsync"/> 啟用 2FA，並把回傳的 recovery codes 包成回應。</summary>
internal sealed class ConfirmTwoFactorEnrollmentCommandHandler(ITwoFactorService twoFactorService)
    : IRequestHandler<ConfirmTwoFactorEnrollmentCommand, ErrorOr<RecoveryCodesResponse>>
{
    public async Task<ErrorOr<RecoveryCodesResponse>> Handle(
        ConfirmTwoFactorEnrollmentCommand request, CancellationToken cancellationToken)
    {
        var result = await twoFactorService.ConfirmEnrollmentAsync(request.UserId, request.Code, cancellationToken);
        return result.Match<ErrorOr<RecoveryCodesResponse>>(
            codes => new RecoveryCodesResponse(codes),
            errors => errors);
    }
}
