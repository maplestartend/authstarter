using AuthStarter.Application.Auth.RefreshToken;
using AuthStarter.Application.Common.Interfaces;
using ErrorOr;
using NSubstitute;

namespace AuthStarter.Application.UnitTests.Auth;

/// <summary>
/// RefreshTokenCommandHandler 的測試：輪替成功時依回傳的 userId 取角色、簽發新 access token，
/// 並回傳輪替後的新 refresh token；輪替失敗（無效／過期／重用偵測）時直接回傳錯誤且不簽發任何權杖。
/// </summary>
public sealed class RefreshTokenCommandHandlerTests
{
    private static readonly Guid UserId = Guid.NewGuid();
    private static readonly DateTimeOffset AccessExpires = new(2026, 6, 29, 12, 15, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset RefreshExpires = new(2026, 7, 6, 12, 0, 0, TimeSpan.Zero);

    private readonly IRefreshTokenService _refreshTokenService = Substitute.For<IRefreshTokenService>();
    private readonly IIdentityService _identityService = Substitute.For<IIdentityService>();
    private readonly IJwtTokenService _jwtTokenService = Substitute.For<IJwtTokenService>();

    private RefreshTokenCommandHandler CreateHandler() => new(_refreshTokenService, _identityService, _jwtTokenService);

    [Fact]
    public async Task Handle_WhenRotationSucceeds_IssuesNewAccessTokenAndReturnsRotatedRefresh()
    {
        var family = Guid.NewGuid();
        ErrorOr<RefreshRotationResult> rotated = new RefreshRotationResult(UserId, "rotated-refresh", family, RefreshExpires);
        _refreshTokenService.RotateAsync("old-refresh", Arg.Any<CancellationToken>()).Returns(rotated);
        IReadOnlyList<string> roles = ["Admin"];
        _identityService.GetRolesAsync(UserId, Arg.Any<CancellationToken>()).Returns(roles);
        _jwtTokenService.CreateAccessToken(UserId, Arg.Any<IEnumerable<string>>())
            .Returns(new AccessToken("new-access-jwt", AccessExpires));

        var result = await CreateHandler().Handle(new RefreshTokenCommand("old-refresh"), TestContext.Current.CancellationToken);

        Assert.False(result.IsError);
        Assert.Equal("new-access-jwt", result.Value.AccessToken);
        Assert.Equal("rotated-refresh", result.Value.RefreshToken);
        Assert.Equal(RefreshExpires, result.Value.RefreshTokenExpiresAt);
        _jwtTokenService.Received(1).CreateAccessToken(UserId, Arg.Is<IEnumerable<string>>(r => r.Contains("Admin")));
    }

    [Fact]
    public async Task Handle_WhenRotationFails_ReturnsErrorAndIssuesNoToken()
    {
        ErrorOr<RefreshRotationResult> reused = Error.Unauthorized("refresh_token.reused", "Refresh token has been revoked.");
        _refreshTokenService.RotateAsync("stolen-refresh", Arg.Any<CancellationToken>()).Returns(reused);

        var result = await CreateHandler().Handle(new RefreshTokenCommand("stolen-refresh"), TestContext.Current.CancellationToken);

        Assert.True(result.IsError);
        Assert.Equal("refresh_token.reused", result.FirstError.Code);
        await _identityService.DidNotReceive().GetRolesAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>());
        _jwtTokenService.DidNotReceive().CreateAccessToken(Arg.Any<Guid>(), Arg.Any<IEnumerable<string>>());
    }
}
