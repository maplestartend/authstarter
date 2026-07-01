using FluentValidation;

namespace AuthStarter.Application.Auth.RefreshToken;

/// <summary>
/// 刷新輸入驗證。只要求 refresh token 非空並設長度上限（界定 base64url 解碼成本）；
/// token 的格式與有效性由 <c>IRefreshTokenService</c> 以固定時間的雜湊比對處理，不在此處洩漏細節。
/// </summary>
internal sealed class RefreshTokenCommandValidator : AbstractValidator<RefreshTokenCommand>
{
    public RefreshTokenCommandValidator()
    {
        RuleFor(command => command.RefreshToken)
            .NotEmpty()
            .MaximumLength(512);
    }
}
