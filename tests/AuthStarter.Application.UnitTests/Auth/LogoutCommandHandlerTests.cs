using AuthStarter.Application.Auth.Logout;
using AuthStarter.Application.Common.Interfaces;
using NSubstitute;

namespace AuthStarter.Application.UnitTests.Auth;

/// <summary>LogoutCommandHandler 的測試：撤銷指定 refresh token 並回傳成功（冪等）。</summary>
public sealed class LogoutCommandHandlerTests
{
    private readonly IRefreshTokenService _refreshTokenService = Substitute.For<IRefreshTokenService>();

    [Fact]
    public async Task Handle_RevokesTheGivenTokenAndReturnsSuccess()
    {
        var handler = new LogoutCommandHandler(_refreshTokenService);

        var result = await handler.Handle(new LogoutCommand("some-refresh"), TestContext.Current.CancellationToken);

        Assert.False(result.IsError);
        await _refreshTokenService.Received(1).RevokeAsync("some-refresh", Arg.Any<CancellationToken>());
    }
}
