using AuthStarter.Application.Auth.Passkey.Common;
using AuthStarter.Application.Common.Interfaces;
using AuthStarter.Application.Common.Messaging;

namespace AuthStarter.Application.Auth.Passkey.ListPasskeys;

/// <summary>委派 <see cref="IPasskeyService.ListAsync"/> 取得使用者的 passkeys 並包成回應。</summary>
internal sealed class ListPasskeysQueryHandler(IPasskeyService passkeyService)
    : IRequestHandler<ListPasskeysQuery, PasskeyListResponse>
{
    public async Task<PasskeyListResponse> Handle(ListPasskeysQuery request, CancellationToken cancellationToken)
    {
        var passkeys = await passkeyService.ListAsync(request.UserId, cancellationToken);
        return new PasskeyListResponse(passkeys);
    }
}
