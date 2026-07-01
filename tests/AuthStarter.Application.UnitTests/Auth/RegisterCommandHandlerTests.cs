using AuthStarter.Application.Auth.Register;
using AuthStarter.Application.Common.Interfaces;
using ErrorOr;
using NSubstitute;

namespace AuthStarter.Application.UnitTests.Auth;

/// <summary>
/// RegisterCommandHandler 的測試，聚焦<strong>反列舉</strong>行為：信箱已存在時必須回傳與成功相同的結果、
/// 且<em>不</em>寄確認信；與帳號是否存在無關的輸入錯誤（如密碼太弱）則照常向上回報。建立成功時則寄出確認信。
/// </summary>
public sealed class RegisterCommandHandlerTests
{
    private const string Email = "user@example.com";
    private const string Password = "correct-horse-battery-staple";

    private readonly IIdentityService _identityService = Substitute.For<IIdentityService>();
    private readonly IAccountEmailSender _accountEmailSender = Substitute.For<IAccountEmailSender>();

    private RegisterCommandHandler CreateHandler() => new(_identityService, _accountEmailSender);

    [Fact]
    public async Task Handle_WhenRegistrationSucceeds_ReturnsSuccess_AndSendsConfirmationEmail()
    {
        var userId = Guid.NewGuid();
        ErrorOr<Guid> created = userId;
        _identityService.RegisterAsync(Email, Password, Arg.Any<CancellationToken>()).Returns(created);
        var ticket = new EmailConfirmationTicket(userId, Email, "encoded-token");
        _identityService.CreateEmailConfirmationTokenAsync(Email, Arg.Any<CancellationToken>()).Returns(ticket);

        var result = await CreateHandler().Handle(new RegisterCommand(Email, Password), TestContext.Current.CancellationToken);

        Assert.False(result.IsError);
        await _accountEmailSender.Received(1).SendEmailConfirmationAsync(ticket, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_WhenEmailAlreadyExists_ReturnsSuccess_AndSendsNoEmail_ToPreventEnumeration()
    {
        ErrorOr<Guid> duplicate = Error.Conflict("identity.duplicate_email", "An account with this email already exists.");
        _identityService.RegisterAsync(Email, Password, Arg.Any<CancellationToken>()).Returns(duplicate);

        var result = await CreateHandler().Handle(new RegisterCommand(Email, Password), TestContext.Current.CancellationToken);

        // 與「成功」完全相同的結果——攻擊者無法藉回應差異判斷信箱是否已註冊；且不對既有帳號寄信。
        Assert.False(result.IsError);
        await _accountEmailSender.DidNotReceive()
            .SendEmailConfirmationAsync(Arg.Any<EmailConfirmationTicket>(), Arg.Any<CancellationToken>());
        await _identityService.DidNotReceive()
            .CreateEmailConfirmationTokenAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_WhenPasswordRejected_PropagatesValidationError_AndSendsNoEmail()
    {
        ErrorOr<Guid> weak = Error.Validation("identity.PasswordTooShort", "Passwords must be at least 12 characters.");
        _identityService.RegisterAsync(Email, "short", Arg.Any<CancellationToken>()).Returns(weak);

        var result = await CreateHandler().Handle(new RegisterCommand(Email, "short"), TestContext.Current.CancellationToken);

        Assert.True(result.IsError);
        Assert.Equal(ErrorType.Validation, result.FirstError.Type);
        Assert.Equal("identity.PasswordTooShort", result.FirstError.Code);
        await _accountEmailSender.DidNotReceive()
            .SendEmailConfirmationAsync(Arg.Any<EmailConfirmationTicket>(), Arg.Any<CancellationToken>());
    }
}
