using FluentValidation;

namespace AuthStarter.Application.Auth.TwoFactor.RegenerateRecoveryCodes;

/// <summary>重產 recovery codes 的輸入驗證：只驗 <c>Code</c>（必填、設長度上限）。<c>UserId</c> 來自存取權杖，不在此驗證。</summary>
internal sealed class RegenerateRecoveryCodesCommandValidator : AbstractValidator<RegenerateRecoveryCodesCommand>
{
    public RegenerateRecoveryCodesCommandValidator()
    {
        RuleFor(command => command.Code)
            .NotEmpty()
            .MaximumLength(32);
    }
}
