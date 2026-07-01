using AuthStarter.Application.Auth.TwoFactor.Common;
using AuthStarter.Application.Common.Interfaces;
using AuthStarter.Application.Common.Messaging;
using ErrorOr;

namespace AuthStarter.Application.Auth.TwoFactor.RegenerateRecoveryCodes;

/// <summary>委派 <see cref="ITwoFactorService.RegenerateRecoveryCodesAsync"/> 重產 recovery codes 並包成回應。</summary>
internal sealed class RegenerateRecoveryCodesCommandHandler(ITwoFactorService twoFactorService)
    : IRequestHandler<RegenerateRecoveryCodesCommand, ErrorOr<RecoveryCodesResponse>>
{
    public async Task<ErrorOr<RecoveryCodesResponse>> Handle(
        RegenerateRecoveryCodesCommand request, CancellationToken cancellationToken)
    {
        var result = await twoFactorService.RegenerateRecoveryCodesAsync(request.UserId, request.Code, cancellationToken);
        return result.Match<ErrorOr<RecoveryCodesResponse>>(
            codes => new RecoveryCodesResponse(codes),
            errors => errors);
    }
}
