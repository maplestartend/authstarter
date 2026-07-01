using FluentValidation;

namespace AuthStarter.Application.Auth.ConfirmEmail;

/// <summary>
/// 確認信箱的輸入驗證：userId 必填、token 必填且設長度上限（界定處理成本）。token 的有效性
/// 由 Identity 的 token provider 把關，此處只擋空值與異常長度。
/// </summary>
internal sealed class ConfirmEmailCommandValidator : AbstractValidator<ConfirmEmailCommand>
{
    public ConfirmEmailCommandValidator()
    {
        RuleFor(command => command.UserId)
            .NotEmpty();

        RuleFor(command => command.Token)
            .NotEmpty()
            .MaximumLength(2048);
    }
}
