using AuthStarter.Application.Auth.TwoFactor.ConfirmEnrollment;
using AuthStarter.Application.Auth.TwoFactor.Disable;
using AuthStarter.Application.Auth.TwoFactor.RegenerateRecoveryCodes;
using AuthStarter.Application.Auth.TwoFactor.StartEnrollment;
using AuthStarter.Application.Auth.TwoFactor.Status;
using AuthStarter.Application.Common.Interfaces;
using ErrorOr;
using NSubstitute;

namespace AuthStarter.Application.UnitTests.Auth;

/// <summary>
/// 2FA 管理 handler 的測試：確認啟用 / 重產 recovery codes 會把 port 回的字串清單包成回應；
/// start / disable / status 則純委派 <see cref="ITwoFactorService"/>。
/// </summary>
public sealed class TwoFactorManagementHandlerTests
{
    private static readonly Guid UserId = Guid.NewGuid();
    private const string Code = "123456";

    private readonly ITwoFactorService _twoFactorService = Substitute.For<ITwoFactorService>();

    [Fact]
    public async Task ConfirmEnrollment_WhenValid_ReturnsRecoveryCodes()
    {
        IReadOnlyList<string> codes = ["aaaa-bbbb", "cccc-dddd"];
        _twoFactorService.ConfirmEnrollmentAsync(UserId, Code, Arg.Any<CancellationToken>()).Returns(ErrorOrFactory.From(codes));

        var handler = new ConfirmTwoFactorEnrollmentCommandHandler(_twoFactorService);
        var result = await handler.Handle(
            new ConfirmTwoFactorEnrollmentCommand(UserId, Code), TestContext.Current.CancellationToken);

        Assert.False(result.IsError);
        Assert.Equal(codes, result.Value.RecoveryCodes);
    }

    [Fact]
    public async Task ConfirmEnrollment_WhenInvalidCode_PropagatesError()
    {
        _twoFactorService.ConfirmEnrollmentAsync(UserId, Code, Arg.Any<CancellationToken>())
            .Returns(Error.Validation("two_factor.invalid_code", "..."));

        var handler = new ConfirmTwoFactorEnrollmentCommandHandler(_twoFactorService);
        var result = await handler.Handle(
            new ConfirmTwoFactorEnrollmentCommand(UserId, Code), TestContext.Current.CancellationToken);

        Assert.True(result.IsError);
        Assert.Equal("two_factor.invalid_code", result.FirstError.Code);
    }

    [Fact]
    public async Task RegenerateRecoveryCodes_WhenValid_ReturnsRecoveryCodes()
    {
        IReadOnlyList<string> codes = ["1111-2222"];
        _twoFactorService.RegenerateRecoveryCodesAsync(UserId, Code, Arg.Any<CancellationToken>())
            .Returns(ErrorOrFactory.From(codes));

        var handler = new RegenerateRecoveryCodesCommandHandler(_twoFactorService);
        var result = await handler.Handle(
            new RegenerateRecoveryCodesCommand(UserId, Code), TestContext.Current.CancellationToken);

        Assert.False(result.IsError);
        Assert.Equal(codes, result.Value.RecoveryCodes);
    }

    [Fact]
    public async Task StartEnrollment_DelegatesToService()
    {
        ErrorOr<TwoFactorEnrollment> enrollment = new TwoFactorEnrollment("abcd efgh", "otpauth://totp/...");
        _twoFactorService.StartEnrollmentAsync(UserId, Arg.Any<CancellationToken>()).Returns(enrollment);

        var handler = new StartTwoFactorEnrollmentCommandHandler(_twoFactorService);
        var result = await handler.Handle(
            new StartTwoFactorEnrollmentCommand(UserId), TestContext.Current.CancellationToken);

        Assert.False(result.IsError);
        Assert.Equal("abcd efgh", result.Value.SharedKey);
    }

    [Fact]
    public async Task Disable_DelegatesToService()
    {
        _twoFactorService.DisableAsync(UserId, Code, Arg.Any<CancellationToken>()).Returns(Result.Success);

        var handler = new DisableTwoFactorCommandHandler(_twoFactorService);
        var result = await handler.Handle(
            new DisableTwoFactorCommand(UserId, Code), TestContext.Current.CancellationToken);

        Assert.False(result.IsError);
    }

    [Fact]
    public async Task Status_DelegatesToService()
    {
        ErrorOr<TwoFactorStatus> status = new TwoFactorStatus(IsEnabled: true, RemainingRecoveryCodes: 7);
        _twoFactorService.GetStatusAsync(UserId, Arg.Any<CancellationToken>()).Returns(status);

        var handler = new GetTwoFactorStatusQueryHandler(_twoFactorService);
        var result = await handler.Handle(
            new GetTwoFactorStatusQuery(UserId), TestContext.Current.CancellationToken);

        Assert.False(result.IsError);
        Assert.True(result.Value.IsEnabled);
        Assert.Equal(7, result.Value.RemainingRecoveryCodes);
    }
}
