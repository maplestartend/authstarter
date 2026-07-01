using FluentValidation;

namespace AuthStarter.Application.Auth.Passkey.RenamePasskey;

/// <summary>
/// 驗證改名輸入：只驗 <c>Name</c>（必填、長度上限）。<c>UserId</c>（來自權杖）與 <c>CredentialId</c>（來自路由）
/// 由 controller 填入，<strong>不</strong>在此驗證；credential 不存在由 service 回 NotFound。
/// </summary>
internal sealed class RenamePasskeyCommandValidator : AbstractValidator<RenamePasskeyCommand>
{
    public RenamePasskeyCommandValidator()
    {
        RuleFor(command => command.Name)
            .NotEmpty()
            .MaximumLength(64);
    }
}
