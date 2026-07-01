using AuthStarter.Application.Auth.ResetPassword;
using AuthStarter.Application.Common.Interfaces;
using ErrorOr;
using NSubstitute;

namespace AuthStarter.Application.UnitTests.Auth;

/// <summary>
/// ResetPasswordCommandHandler 的測試：重設成功時撤銷該使用者所有 refresh token 並回成功；
/// 重設失敗（token 無效／密碼不合規）時透傳錯誤、<strong>不</strong>撤銷任何 token。
/// </summary>
public sealed class ResetPasswordCommandHandlerTests
{
    private const string Email = "user@example.com";
    private const string Token = "encoded-token";
    private const string NewPassword = "correct-horse-battery-staple";

    private readonly IIdentityService _identityService = Substitute.For<IIdentityService>();
    private readonly IRefreshTokenService _refreshTokenService = Substitute.For<IRefreshTokenService>();

    private ResetPasswordCommandHandler CreateHandler() => new(_identityService, _refreshTokenService);

    [Fact]
    public async Task Handle_WhenResetSucceeds_RevokesAllRefreshTokens_AndReturnsSuccess()
    {
        var userId = Guid.NewGuid();
        ErrorOr<Guid> reset = userId;
        _identityService.ResetPasswordAsync(Email, Token, NewPassword, Arg.Any<CancellationToken>()).Returns(reset);

        var result = await CreateHandler()
            .Handle(new ResetPasswordCommand(Email, Token, NewPassword), TestContext.Current.CancellationToken);

        Assert.False(result.IsError);
        await _refreshTokenService.Received(1).RevokeAllForUserAsync(userId, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_WhenTokenInvalid_PropagatesError_AndRevokesNothing()
    {
        ErrorOr<Guid> invalid =
            Error.Validation("auth.invalid_reset_token", "The password reset link is invalid or has expired.");
        _identityService.ResetPasswordAsync(Email, Token, NewPassword, Arg.Any<CancellationToken>()).Returns(invalid);

        var result = await CreateHandler()
            .Handle(new ResetPasswordCommand(Email, Token, NewPassword), TestContext.Current.CancellationToken);

        Assert.True(result.IsError);
        Assert.Equal("auth.invalid_reset_token", result.FirstError.Code);
        await _refreshTokenService.DidNotReceive()
            .RevokeAllForUserAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }
}
