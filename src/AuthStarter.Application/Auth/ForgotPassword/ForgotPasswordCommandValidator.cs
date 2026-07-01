using FluentValidation;

namespace AuthStarter.Application.Auth.ForgotPassword;

/// <summary>發起密碼重設的輸入驗證：email 必填且格式正確。</summary>
internal sealed class ForgotPasswordCommandValidator : AbstractValidator<ForgotPasswordCommand>
{
    public ForgotPasswordCommandValidator()
    {
        RuleFor(command => command.Email)
            .NotEmpty()
            .EmailAddress()
            .MaximumLength(256);
    }
}
