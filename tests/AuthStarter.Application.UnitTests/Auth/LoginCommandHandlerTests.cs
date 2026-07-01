using AuthStarter.Application.Auth.Login;
using AuthStarter.Application.Common.Interfaces;
using ErrorOr;
using NSubstitute;

namespace AuthStarter.Application.UnitTests.Auth;

/// <summary>
/// LoginCommandHandler 的測試：憑證有效且未啟用 2FA 時簽發一對權杖；憑證有效但<strong>已啟用 2FA</strong>時
/// 改回 MFA 暫時權杖挑戰且<em>不</em>簽發權杖；憑證無效時回通用錯誤且不簽發任何東西。
/// </summary>
public sealed class LoginCommandHandlerTests
{
    private const string Email = "user@example.com";
    private const string Password = "correct-horse-battery-staple";

    private static readonly Guid UserId = Guid.NewGuid();
    private static readonly DateTimeOffset AccessExpires = new(2026, 6, 29, 12, 15, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset RefreshExpires = new(2026, 7, 6, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset MfaExpires = new(2026, 6, 29, 12, 5, 0, TimeSpan.Zero);

    private readonly IIdentityService _identityService = Substitute.For<IIdentityService>();
    private readonly ITwoFactorService _twoFactorService = Substitute.For<ITwoFactorService>();
    private readonly IJwtTokenService _jwtTokenService = Substitute.For<IJwtTokenService>();
    private readonly IRefreshTokenService _refreshTokenService = Substitute.For<IRefreshTokenService>();

    private LoginCommandHandler CreateHandler() =>
        new(_identityService, _twoFactorService, _jwtTokenService, _refreshTokenService);

    [Fact]
    public async Task Handle_WhenCredentialsValid_NoTwoFactor_IssuesTokens()
    {
        IReadOnlyList<string> roles = ["Admin"];
        ErrorOr<AuthenticatedUser> authed = new AuthenticatedUser(UserId, roles);
        _identityService.ValidateCredentialsAsync(Email, Password, Arg.Any<CancellationToken>()).Returns(authed);
        _twoFactorService.IsEnabledAsync(UserId, Arg.Any<CancellationToken>()).Returns(false);
        _jwtTokenService.CreateAccessToken(UserId, Arg.Any<IEnumerable<string>>())
            .Returns(new AccessToken("access-jwt", AccessExpires));
        _refreshTokenService.IssueAsync(UserId, Arg.Any<CancellationToken>())
            .Returns(new RefreshTokenResult("refresh-raw", Guid.NewGuid(), RefreshExpires));

        var result = await CreateHandler().Handle(new LoginCommand(Email, Password), TestContext.Current.CancellationToken);

        Assert.False(result.IsError);
        Assert.False(result.Value.RequiresTwoFactor);
        Assert.NotNull(result.Value.Tokens);
        Assert.Equal("access-jwt", result.Value.Tokens!.AccessToken);
        Assert.Equal("refresh-raw", result.Value.Tokens.RefreshToken);
        Assert.Null(result.Value.TwoFactor);
    }

    [Fact]
    public async Task Handle_WhenCredentialsValid_TwoFactorEnabled_ReturnsChallenge_AndIssuesNoTokens()
    {
        IReadOnlyList<string> roles = [];
        ErrorOr<AuthenticatedUser> authed = new AuthenticatedUser(UserId, roles);
        _identityService.ValidateCredentialsAsync(Email, Password, Arg.Any<CancellationToken>()).Returns(authed);
        _twoFactorService.IsEnabledAsync(UserId, Arg.Any<CancellationToken>()).Returns(true);
        _jwtTokenService.CreateTwoFactorToken(UserId).Returns(new TwoFactorToken("mfa-token", MfaExpires));

        var result = await CreateHandler().Handle(new LoginCommand(Email, Password), TestContext.Current.CancellationToken);

        Assert.False(result.IsError);
        Assert.True(result.Value.RequiresTwoFactor);
        Assert.NotNull(result.Value.TwoFactor);
        Assert.Equal("mfa-token", result.Value.TwoFactor!.MfaToken);
        Assert.Equal(MfaExpires, result.Value.TwoFactor.ExpiresAt);
        Assert.Null(result.Value.Tokens);

        // 第一階段不得簽發 access／refresh。
        _jwtTokenService.DidNotReceive().CreateAccessToken(Arg.Any<Guid>(), Arg.Any<IEnumerable<string>>());
        await _refreshTokenService.DidNotReceive().IssueAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_WhenCredentialsInvalid_ReturnsError_AndIssuesNothing()
    {
        ErrorOr<AuthenticatedUser> invalid = Error.Unauthorized("auth.invalid_credentials", "Invalid email or password.");
        _identityService.ValidateCredentialsAsync(Email, Password, Arg.Any<CancellationToken>()).Returns(invalid);

        var result = await CreateHandler().Handle(new LoginCommand(Email, Password), TestContext.Current.CancellationToken);

        Assert.True(result.IsError);
        Assert.Equal("auth.invalid_credentials", result.FirstError.Code);

        await _twoFactorService.DidNotReceive().IsEnabledAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>());
        _jwtTokenService.DidNotReceive().CreateAccessToken(Arg.Any<Guid>(), Arg.Any<IEnumerable<string>>());
        await _refreshTokenService.DidNotReceive().IssueAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }
}
