using AuthStarter.Application.Auth.ResendConfirmation;
using AuthStarter.Application.Common.Interfaces;
using NSubstitute;

namespace AuthStarter.Application.UnitTests.Auth;

/// <summary>
/// ResendConfirmationCommandHandler 的測試：有 ticket（帳號存在且未確認）時寄出確認信；無 ticket（不存在／已確認）時
/// 不寄信。兩種情形都回傳通用成功（反列舉）。
/// </summary>
public sealed class ResendConfirmationCommandHandlerTests
{
    private const string Email = "user@example.com";

    private readonly IIdentityService _identityService = Substitute.For<IIdentityService>();
    private readonly IAccountEmailSender _accountEmailSender = Substitute.For<IAccountEmailSender>();

    private ResendConfirmationCommandHandler CreateHandler() => new(_identityService, _accountEmailSender);

    [Fact]
    public async Task Handle_WhenTicketIssued_SendsEmail_AndReturnsSuccess()
    {
        var ticket = new EmailConfirmationTicket(Guid.NewGuid(), Email, "encoded-token");
        _identityService.CreateEmailConfirmationTokenAsync(Email, Arg.Any<CancellationToken>()).Returns(ticket);

        var result = await CreateHandler().Handle(new ResendConfirmationCommand(Email), TestContext.Current.CancellationToken);

        Assert.False(result.IsError);
        await _accountEmailSender.Received(1).SendEmailConfirmationAsync(ticket, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_WhenNoTicket_SendsNothing_AndStillReturnsSuccess()
    {
        _identityService.CreateEmailConfirmationTokenAsync(Email, Arg.Any<CancellationToken>())
            .Returns((EmailConfirmationTicket?)null);

        var result = await CreateHandler().Handle(new ResendConfirmationCommand(Email), TestContext.Current.CancellationToken);

        // 反列舉：不存在／已確認的信箱也回相同的成功，且不寄信。
        Assert.False(result.IsError);
        await _accountEmailSender.DidNotReceive()
            .SendEmailConfirmationAsync(Arg.Any<EmailConfirmationTicket>(), Arg.Any<CancellationToken>());
    }
}
