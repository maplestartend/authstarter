using AuthStarter.Application.Common.Interfaces;
using AuthStarter.Application.Common.Messaging;
using ErrorOr;

namespace AuthStarter.Application.Auth.Passkey.RegisterBegin;

/// <summary>委派 <see cref="IPasskeyService.CreateRegistrationOptionsAsync"/> 取得 WebAuthn creation options JSON。</summary>
internal sealed class BeginPasskeyRegistrationCommandHandler(IPasskeyService passkeyService)
    : IRequestHandler<BeginPasskeyRegistrationCommand, ErrorOr<string>>
{
    public Task<ErrorOr<string>> Handle(BeginPasskeyRegistrationCommand request, CancellationToken cancellationToken) =>
        passkeyService.CreateRegistrationOptionsAsync(request.UserId, cancellationToken);
}
