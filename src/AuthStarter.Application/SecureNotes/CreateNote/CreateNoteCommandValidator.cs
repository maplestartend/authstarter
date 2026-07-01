using FluentValidation;

namespace AuthStarter.Application.SecureNotes.CreateNote;

/// <summary>建立筆記的輸入驗證：標題／內文必填並設長度上限（界定加密與儲存成本）、分類須為合法 enum、標籤數量與長度設上限。</summary>
internal sealed class CreateNoteCommandValidator : AbstractValidator<CreateNoteCommand>
{
    public CreateNoteCommandValidator()
    {
        RuleFor(command => command.Title)
            .NotEmpty()
            .MaximumLength(200);

        RuleFor(command => command.Content)
            .NotEmpty()
            .MaximumLength(10_000);

        RuleFor(command => command.Category)
            .IsInEnum();

        // 標籤可省略；若提供則限制數量與每個標籤的長度（避免無界輸入）。
        When(command => command.Tags is not null, () =>
        {
            RuleFor(command => command.Tags!.Count)
                .LessThanOrEqualTo(20)
                .WithName("Tags");

            RuleForEach(command => command.Tags)
                .NotEmpty()
                .MaximumLength(50);
        });
    }
}
