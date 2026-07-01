using AuthStarter.Application.Users.UpdateProfile;

namespace AuthStarter.Application.UnitTests.Users;

/// <summary>
/// UpdateProfile 驗證器測試：界定全名長度與出生日期範圍的接受／拒絕條件。全名與出生日期皆可省略（清空），
/// UserId 不驗證（由權杖覆寫）。
/// </summary>
public sealed class UpdateProfileValidatorTests
{
    private static readonly UpdateProfileCommandValidator Validator = new();

    [Fact]
    public void AllFieldsNull_Passes_MeaningClearProfile()
    {
        var result = Validator.Validate(new UpdateProfileCommand(FullName: null, DateOfBirth: null));
        Assert.True(result.IsValid);
    }

    [Fact]
    public void ValidNameAndPastDate_Passes()
    {
        var result = Validator.Validate(new UpdateProfileCommand("Ada Lovelace", new DateOnly(1990, 5, 20)));
        Assert.True(result.IsValid);
    }

    [Fact]
    public void NameAtMaxLength_Passes_OverMaxLength_Fails()
    {
        Assert.True(Validator.Validate(new UpdateProfileCommand(new string('a', 200), null)).IsValid);
        Assert.False(Validator.Validate(new UpdateProfileCommand(new string('a', 201), null)).IsValid);
    }

    [Fact]
    public void FutureDateOfBirth_Fails()
    {
        var future = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(1);
        var result = Validator.Validate(new UpdateProfileCommand("X", future));
        Assert.False(result.IsValid);
    }

    [Fact]
    public void DateOfBirthBefore1900_Fails()
    {
        var result = Validator.Validate(new UpdateProfileCommand("X", new DateOnly(1899, 12, 31)));
        Assert.False(result.IsValid);
    }
}
