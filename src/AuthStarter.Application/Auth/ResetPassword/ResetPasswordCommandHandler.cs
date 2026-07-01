using AuthStarter.Application.Common.Interfaces;
using AuthStarter.Application.Common.Messaging;
using ErrorOr;

namespace AuthStarter.Application.Auth.ResetPassword;

/// <summary>
/// 完成密碼重設：委派 <see cref="IIdentityService.ResetPasswordAsync"/> 設定新密碼，成功後立即
/// <strong>撤銷該使用者所有 refresh token</strong>（<see cref="IRefreshTokenService.RevokeAllForUserAsync"/>）——
/// 密碼重設通常意味著帳號可能遭盜用，必須讓既存的 session 全數失效。
/// </summary>
/// <remarks>
/// 已簽發的短期 access JWT（15 分）不在撤銷範圍（自包含、無狀態），會在到期後自然失效；refresh 一旦被撤，
/// 攻擊者便無法續命。此取捨記於 README 的 token 生命週期章節。
/// </remarks>
internal sealed class ResetPasswordCommandHandler(
    IIdentityService identityService,
    IRefreshTokenService refreshTokenService) : IRequestHandler<ResetPasswordCommand, ErrorOr<Success>>
{
    public async Task<ErrorOr<Success>> Handle(ResetPasswordCommand request, CancellationToken cancellationToken)
    {
        var result = await identityService.ResetPasswordAsync(
            request.Email, request.Token, request.NewPassword, cancellationToken);
        if (result.IsError)
        {
            return result.Errors;
        }

        await refreshTokenService.RevokeAllForUserAsync(result.Value, cancellationToken);
        return Result.Success;
    }
}
