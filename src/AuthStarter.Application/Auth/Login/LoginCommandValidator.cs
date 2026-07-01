using FluentValidation;

namespace AuthStarter.Application.Auth.Login;

/// <summary>
/// 登入輸入驗證。email 與密碼皆必填；密碼<strong>刻意不</strong>檢查長度／複雜度——那些是註冊時的規則，
/// 在登入時施加只會洩漏密碼政策，且既有帳號的密碼可能早於規則變更。密碼僅設長度上限以界定雜湊運算成本。
/// </summary>
internal sealed class LoginCommandValidator : AbstractValidator<LoginCommand>
{
    public LoginCommandValidator()
    {
        RuleFor(command => command.Email)
            .NotEmpty()
            .EmailAddress()
            .MaximumLength(256);

        RuleFor(command => command.Password)
            .NotEmpty()
            .MaximumLength(128);
    }
}
