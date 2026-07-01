using AuthStarter.Application.Common.Interfaces;
using AuthStarter.Application.Common.Messaging;
using ErrorOr;

namespace AuthStarter.Application.Auth.Passkey.RenamePasskey;

/// <summary>委派 <see cref="IPasskeyService.RenameAsync"/> 重新命名指定 passkey。</summary>
internal sealed class RenamePasskeyCommandHandler(IPasskeyService passkeyService)
    : IRequestHandler<RenamePasskeyCommand, ErrorOr<Success>>
{
    public Task<ErrorOr<Success>> Handle(RenamePasskeyCommand request, CancellationToken cancellationToken) =>
        passkeyService.RenameAsync(request.UserId, request.CredentialId, request.Name, cancellationToken);
}
