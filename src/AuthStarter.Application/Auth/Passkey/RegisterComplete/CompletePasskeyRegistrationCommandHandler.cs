using AuthStarter.Application.Common.Interfaces;
using AuthStarter.Application.Common.Messaging;
using ErrorOr;

namespace AuthStarter.Application.Auth.Passkey.RegisterComplete;

/// <summary>委派 <see cref="IPasskeyService.CompleteRegistrationAsync"/> 驗證 attestation 並存入 passkey。</summary>
internal sealed class CompletePasskeyRegistrationCommandHandler(IPasskeyService passkeyService)
    : IRequestHandler<CompletePasskeyRegistrationCommand, ErrorOr<Success>>
{
    public Task<ErrorOr<Success>> Handle(
        CompletePasskeyRegistrationCommand request, CancellationToken cancellationToken) =>
        passkeyService.CompleteRegistrationAsync(
            request.UserId, request.CredentialJson, request.Name, cancellationToken);
}
