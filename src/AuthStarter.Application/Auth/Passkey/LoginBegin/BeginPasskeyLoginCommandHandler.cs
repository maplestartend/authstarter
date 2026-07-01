using AuthStarter.Application.Common.Interfaces;
using AuthStarter.Application.Common.Messaging;

namespace AuthStarter.Application.Auth.Passkey.LoginBegin;

/// <summary>委派 <see cref="IPasskeyService.CreateLoginOptionsAsync"/> 取得 WebAuthn request options JSON。</summary>
internal sealed class BeginPasskeyLoginCommandHandler(IPasskeyService passkeyService)
    : IRequestHandler<BeginPasskeyLoginCommand, string>
{
    public Task<string> Handle(BeginPasskeyLoginCommand request, CancellationToken cancellationToken) =>
        passkeyService.CreateLoginOptionsAsync(request.Email, cancellationToken);
}
