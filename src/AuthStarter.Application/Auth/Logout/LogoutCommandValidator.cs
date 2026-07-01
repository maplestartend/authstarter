using FluentValidation;

namespace AuthStarter.Application.Auth.Logout;

/// <summary>登出輸入驗證。只要求 refresh token 非空並設長度上限。</summary>
internal sealed class LogoutCommandValidator : AbstractValidator<LogoutCommand>
{
    public LogoutCommandValidator()
    {
        RuleFor(command => command.RefreshToken)
            .NotEmpty()
            .MaximumLength(512);
    }
}
