using FluentValidation;

namespace AuthStarter.Application.Auth.ResendConfirmation;

/// <summary>重寄確認信的輸入驗證：email 必填且格式正確。</summary>
internal sealed class ResendConfirmationCommandValidator : AbstractValidator<ResendConfirmationCommand>
{
    public ResendConfirmationCommandValidator()
    {
        RuleFor(command => command.Email)
            .NotEmpty()
            .EmailAddress()
            .MaximumLength(256);
    }
}
