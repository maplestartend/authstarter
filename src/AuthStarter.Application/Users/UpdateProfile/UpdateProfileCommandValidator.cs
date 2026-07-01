using FluentValidation;

namespace AuthStarter.Application.Users.UpdateProfile;

/// <summary>
/// 更新個人資料的輸入驗證：全名可省略（null／空白＝清空），若提供則設長度上限；出生日期若提供須為合理的過去日期
/// （不可未來、且不早於 1900）。UserId 不驗證（由權杖覆寫）。
/// </summary>
internal sealed class UpdateProfileCommandValidator : AbstractValidator<UpdateProfileCommand>
{
    // 合理下限，擋掉明顯無效的年份（例如 0001）；上限以「今天」為界，杜絕未來出生日期。
    private static readonly DateOnly MinDateOfBirth = new(1900, 1, 1);

    public UpdateProfileCommandValidator()
    {
        // null 允許（清空）；MaximumLength 對 null 視為通過，故不需 When 包裹。
        RuleFor(command => command.FullName)
            .MaximumLength(200);

        When(command => command.DateOfBirth.HasValue, () =>
            RuleFor(command => command.DateOfBirth!.Value)
                .Must(BeAReasonablePastDate)
                .WithName("DateOfBirth")
                .WithMessage("Date of birth must be a valid date in the past (on or after 1900-01-01)."));
    }

    private static bool BeAReasonablePastDate(DateOnly date) =>
        date >= MinDateOfBirth && date <= DateOnly.FromDateTime(DateTime.UtcNow);
}
