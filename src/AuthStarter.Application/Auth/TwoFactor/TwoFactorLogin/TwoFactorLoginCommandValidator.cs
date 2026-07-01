using FluentValidation;

namespace AuthStarter.Application.Auth.TwoFactor.TwoFactorLogin;

/// <summary>登入第二階段的輸入驗證：MFA 暫時權杖與第二因素 code 皆必填並設長度上限（界定處理成本）。</summary>
internal sealed class TwoFactorLoginCommandValidator : AbstractValidator<TwoFactorLoginCommand>
{
    public TwoFactorLoginCommandValidator()
    {
        RuleFor(command => command.MfaToken)
            .NotEmpty()
            .MaximumLength(4096);

        RuleFor(command => command.Code)
            .NotEmpty()
            .MaximumLength(32);
    }
}
