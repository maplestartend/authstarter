using AuthStarter.Application.Auth.ForgotPassword;
using AuthStarter.Application.Common.Interfaces;
using NSubstitute;

namespace AuthStarter.Application.UnitTests.Auth;

/// <summary>
/// ForgotPasswordCommandHandler 的測試：有 ticket（帳號存在且信箱已確認）時寄出重設信；無 ticket（不存在／未確認）時
/// 不寄信。兩種情形都回傳通用成功（反列舉）。
/// </summary>
public sealed class ForgotPasswordCommandHandlerTests
{
    private const string Email = "user@example.com";

    private readonly IIdentityService _identityService = Substitute.For<IIdentityService>();
    private readonly IAccountEmailSender _accountEmailSender = Substitute.For<IAccountEmailSender>();

    private ForgotPasswordCommandHandler CreateHandler() => new(_identityService, _accountEmailSender);

    [Fact]
    public async Task Handle_WhenTicketIssued_SendsEmail_AndReturnsSuccess()
    {
        var ticket = new PasswordResetTicket(Guid.NewGuid(), Email, "encoded-token");
        _identityService.CreatePasswordResetTokenAsync(Email, Arg.Any<CancellationToken>()).Returns(ticket);

        var result = await CreateHandler().Handle(new ForgotPasswordCommand(Email), TestContext.Current.CancellationToken);

        Assert.False(result.IsError);
        await _accountEmailSender.Received(1).SendPasswordResetAsync(ticket, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_WhenNoTicket_SendsNothing_AndStillReturnsSuccess()
    {
        _identityService.CreatePasswordResetTokenAsync(Email, Arg.Any<CancellationToken>())
            .Returns((PasswordResetTicket?)null);

        var result = await CreateHandler().Handle(new ForgotPasswordCommand(Email), TestContext.Current.CancellationToken);

        // 反列舉：不存在／未確認的信箱也回相同的成功，且不寄信。
        Assert.False(result.IsError);
        await _accountEmailSender.DidNotReceive()
            .SendPasswordResetAsync(Arg.Any<PasswordResetTicket>(), Arg.Any<CancellationToken>());
    }
}
