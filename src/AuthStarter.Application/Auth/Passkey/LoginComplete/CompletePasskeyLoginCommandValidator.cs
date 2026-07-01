using FluentValidation;

namespace AuthStarter.Application.Auth.Passkey.LoginComplete;

/// <summary>驗證完成登入的輸入：assertion credential JSON 必填且設長度上限（WebAuthn 回應可達數 KB）。</summary>
internal sealed class CompletePasskeyLoginCommandValidator : AbstractValidator<CompletePasskeyLoginCommand>
{
    public CompletePasskeyLoginCommandValidator()
    {
        RuleFor(command => command.CredentialJson)
            .NotEmpty()
            .MaximumLength(16384);
    }
}
