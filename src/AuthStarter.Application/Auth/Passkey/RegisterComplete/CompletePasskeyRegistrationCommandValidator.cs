using FluentValidation;

namespace AuthStarter.Application.Auth.Passkey.RegisterComplete;

/// <summary>
/// 驗證完成註冊的輸入：credential JSON 必填且設長度上限（WebAuthn 回應可達數 KB），名稱可選但設長度上限。
/// <c>UserId</c> 來自存取權杖、由 controller 填入，<strong>不</strong>在此驗證。
/// </summary>
internal sealed class CompletePasskeyRegistrationCommandValidator
    : AbstractValidator<CompletePasskeyRegistrationCommand>
{
    public CompletePasskeyRegistrationCommandValidator()
    {
        RuleFor(command => command.CredentialJson)
            .NotEmpty()
            .MaximumLength(16384);

        RuleFor(command => command.Name)
            .MaximumLength(64);
    }
}
