using FluentValidation;

namespace AuthStarter.Application.Auth.Register;

/// <summary>
/// 註冊輸入驗證。email 必填且格式正確；密碼長度下限對齊 Identity 的
/// <c>Password.RequiredLength = 12</c>，並設上限以界定 Argon2id 的運算成本（避免超長輸入造成的 DoS）。
/// 由 Api 的 <c>ValidationFilter</c> 在進入 handler 前執行，失敗回傳 RFC 9457 的 400。
/// </summary>
internal sealed class RegisterCommandValidator : AbstractValidator<RegisterCommand>
{
    public RegisterCommandValidator()
    {
        RuleFor(command => command.Email)
            .NotEmpty()
            .EmailAddress()
            .MaximumLength(256);

        RuleFor(command => command.Password)
            .NotEmpty()
            .MinimumLength(12)
            .MaximumLength(128);
    }
}
