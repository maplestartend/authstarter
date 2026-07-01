using AuthStarter.Application.Common.Interfaces;
using AuthStarter.Application.Common.Messaging;
using ErrorOr;

namespace AuthStarter.Application.Auth.ResendConfirmation;

/// <summary>
/// 重寄信箱確認信。向 <see cref="IIdentityService"/> 索取確認 ticket：若帳號不存在或已確認會得到 <c>null</c>，
/// 此時<em>不</em>寄信；否則交給 <see cref="IAccountEmailSender"/>（盡力而為）寄出。無論如何都回傳通用成功
/// （反列舉——攻擊者無法藉回應差異判斷信箱是否存在或已確認）。
/// </summary>
internal sealed class ResendConfirmationCommandHandler(
    IIdentityService identityService,
    IAccountEmailSender accountEmailSender) : IRequestHandler<ResendConfirmationCommand, ErrorOr<Success>>
{
    public async Task<ErrorOr<Success>> Handle(ResendConfirmationCommand request, CancellationToken cancellationToken)
    {
        var ticket = await identityService.CreateEmailConfirmationTokenAsync(request.Email, cancellationToken);
        if (ticket is not null)
        {
            await accountEmailSender.SendEmailConfirmationAsync(ticket, cancellationToken);
        }

        return Result.Success;
    }
}
