using FluentValidation;

namespace AuthStarter.Application.Auth.TwoFactor.ConfirmEnrollment;

/// <summary>
/// 確認 2FA 設定的輸入驗證：只驗 <c>Code</c>（必填、設長度上限以容納可能的空格／分隔）。
/// <c>UserId</c> 來自存取權杖、由 controller 填入，<strong>不</strong>在此驗證（不信任請求主體提供的 UserId）。
/// </summary>
internal sealed class ConfirmTwoFactorEnrollmentCommandValidator
    : AbstractValidator<ConfirmTwoFactorEnrollmentCommand>
{
    public ConfirmTwoFactorEnrollmentCommandValidator()
    {
        RuleFor(command => command.Code)
            .NotEmpty()
            .MaximumLength(32);
    }
}
