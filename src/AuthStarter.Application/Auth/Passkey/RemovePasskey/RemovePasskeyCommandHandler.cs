using AuthStarter.Application.Common.Interfaces;
using AuthStarter.Application.Common.Messaging;
using ErrorOr;

namespace AuthStarter.Application.Auth.Passkey.RemovePasskey;

/// <summary>委派 <see cref="IPasskeyService.RemoveAsync"/> 移除指定 passkey（冪等）。</summary>
internal sealed class RemovePasskeyCommandHandler(IPasskeyService passkeyService)
    : IRequestHandler<RemovePasskeyCommand, ErrorOr<Success>>
{
    public Task<ErrorOr<Success>> Handle(RemovePasskeyCommand request, CancellationToken cancellationToken) =>
        passkeyService.RemoveAsync(request.UserId, request.CredentialId, cancellationToken);
}
