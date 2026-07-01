using AuthStarter.Application.Common.Interfaces;
using AuthStarter.Application.Common.Messaging;
using ErrorOr;

namespace AuthStarter.Application.Auth.ConfirmEmail;

/// <summary>
/// 委派 <see cref="IIdentityService.ConfirmEmailAsync"/> 完成信箱確認。所有失敗情形（token 無效／過期、
/// 帳號不存在）皆由 port 抹平為相同的通用驗證錯誤，handler 僅透傳結果。
/// </summary>
internal sealed class ConfirmEmailCommandHandler(IIdentityService identityService)
    : IRequestHandler<ConfirmEmailCommand, ErrorOr<Success>>
{
    public Task<ErrorOr<Success>> Handle(ConfirmEmailCommand request, CancellationToken cancellationToken) =>
        identityService.ConfirmEmailAsync(request.UserId, request.Token, cancellationToken);
}
