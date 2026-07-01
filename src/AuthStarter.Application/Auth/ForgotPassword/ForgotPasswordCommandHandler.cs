using AuthStarter.Application.Common.Interfaces;
using AuthStarter.Application.Common.Messaging;
using ErrorOr;

namespace AuthStarter.Application.Auth.ForgotPassword;

/// <summary>
/// 發起密碼重設。向 <see cref="IIdentityService"/> 索取重設 ticket：若帳號不存在或信箱未確認會得到 <c>null</c>，
/// 此時<em>不</em>寄信；否則交給 <see cref="IAccountEmailSender"/>（盡力而為）寄出重設連結。無論如何都回傳通用成功
/// （反列舉——回應內容與時間皆不洩漏信箱是否存在或是否已確認）。
/// </summary>
internal sealed class ForgotPasswordCommandHandler(
    IIdentityService identityService,
    IAccountEmailSender accountEmailSender) : IRequestHandler<ForgotPasswordCommand, ErrorOr<Success>>
{
    public async Task<ErrorOr<Success>> Handle(ForgotPasswordCommand request, CancellationToken cancellationToken)
    {
        var ticket = await identityService.CreatePasswordResetTokenAsync(request.Email, cancellationToken);
        if (ticket is not null)
        {
            await accountEmailSender.SendPasswordResetAsync(ticket, cancellationToken);
        }

        return Result.Success;
    }
}
