using FluentValidation;

namespace AuthStarter.Application.Auth.ResetPassword;

/// <summary>
/// 密碼重設的輸入驗證：email 必填且格式正確、token 必填且設長度上限、新密碼長度下限對齊 Identity 的
/// <c>Password.RequiredLength = 12</c> 並設上限（界定 Argon2id 成本）。其餘複雜度規則由 Identity 把關。
/// </summary>
internal sealed class ResetPasswordCommandValidator : AbstractValidator<ResetPasswordCommand>
{
    public ResetPasswordCommandValidator()
    {
        RuleFor(command => command.Email)
            .NotEmpty()
            .EmailAddress()
            .MaximumLength(256);

        RuleFor(command => command.Token)
            .NotEmpty()
            .MaximumLength(2048);

        RuleFor(command => command.NewPassword)
            .NotEmpty()
            .MinimumLength(12)
            .MaximumLength(128);
    }
}
