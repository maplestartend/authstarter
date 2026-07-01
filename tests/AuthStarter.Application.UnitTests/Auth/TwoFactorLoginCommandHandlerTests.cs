using AuthStarter.Application.Auth.TwoFactor.TwoFactorLogin;
using AuthStarter.Application.Common.Interfaces;
using ErrorOr;
using NSubstitute;

namespace AuthStarter.Application.UnitTests.Auth;

/// <summary>
/// TwoFactorLoginCommandHandler 的測試：MFA 暫時權杖無效 → 直接回錯；第二因素驗證失敗 → 回錯且不簽發；
/// 兩關皆過 → 簽發一對權杖（access + refresh）。
/// </summary>
public sealed class TwoFactorLoginCommandHandlerTests
{
    private const string MfaToken = "mfa-token";
    private const string Code = "123456";
    private static readonly Guid UserId = Guid.NewGuid();
    private static readonly DateTimeOffset AccessExpires = new(2026, 6, 29, 12, 15, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset RefreshExpires = new(2026, 7, 6, 12, 0, 0, TimeSpan.Zero);

    private readonly IJwtTokenService _jwtTokenService = Substitute.For<IJwtTokenService>();
    private readonly ITwoFactorService _twoFactorService = Substitute.For<ITwoFactorService>();
    private readonly IIdentityService _identityService = Substitute.For<IIdentityService>();
    private readonly IRefreshTokenService _refreshTokenService = Substitute.For<IRefreshTokenService>();

    private TwoFactorLoginCommandHandler CreateHandler() =>
        new(_jwtTokenService, _twoFactorService, _identityService, _refreshTokenService);

    [Fact]
    public async Task Handle_WhenMfaTokenInvalid_ReturnsError_AndDoesNotVerify()
    {
        _jwtTokenService.ValidateTwoFactorTokenAsync(MfaToken)
            .Returns(Error.Unauthorized("two_factor.invalid_token", "..."));

        var result = await CreateHandler()
            .Handle(new TwoFactorLoginCommand(MfaToken, Code), TestContext.Current.CancellationToken);

        Assert.True(result.IsError);
        Assert.Equal("two_factor.invalid_token", result.FirstError.Code);
        await _twoFactorService.DidNotReceive()
            .VerifyForLoginAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<bool>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_WhenCodeInvalid_ReturnsError_AndIssuesNothing()
    {
        _jwtTokenService.ValidateTwoFactorTokenAsync(MfaToken).Returns(UserId);
        _twoFactorService.VerifyForLoginAsync(UserId, Code, false, Arg.Any<CancellationToken>())
            .Returns(Error.Unauthorized("two_factor.invalid_code", "..."));

        var result = await CreateHandler()
            .Handle(new TwoFactorLoginCommand(MfaToken, Code), TestContext.Current.CancellationToken);

        Assert.True(result.IsError);
        Assert.Equal("two_factor.invalid_code", result.FirstError.Code);
        _jwtTokenService.DidNotReceive().CreateAccessToken(Arg.Any<Guid>(), Arg.Any<IEnumerable<string>>());
        await _refreshTokenService.DidNotReceive().IssueAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_WhenValid_IssuesTokens()
    {
        IReadOnlyList<string> roles = ["Admin"];
        _jwtTokenService.ValidateTwoFactorTokenAsync(MfaToken).Returns(UserId);
        _twoFactorService.VerifyForLoginAsync(UserId, Code, false, Arg.Any<CancellationToken>()).Returns(UserId);
        _identityService.GetRolesAsync(UserId, Arg.Any<CancellationToken>()).Returns(roles);
        _jwtTokenService.CreateAccessToken(UserId, Arg.Any<IEnumerable<string>>())
            .Returns(new AccessToken("access-jwt", AccessExpires));
        _refreshTokenService.IssueAsync(UserId, Arg.Any<CancellationToken>())
            .Returns(new RefreshTokenResult("refresh-raw", Guid.NewGuid(), RefreshExpires));

        var result = await CreateHandler()
            .Handle(new TwoFactorLoginCommand(MfaToken, Code), TestContext.Current.CancellationToken);

        Assert.False(result.IsError);
        Assert.Equal("access-jwt", result.Value.AccessToken);
        Assert.Equal("refresh-raw", result.Value.RefreshToken);
        _jwtTokenService.Received(1).CreateAccessToken(UserId, Arg.Is<IEnumerable<string>>(r => r.Contains("Admin")));
    }

    [Fact]
    public async Task Handle_WithRecoveryCode_PassesFlagToVerifier()
    {
        _jwtTokenService.ValidateTwoFactorTokenAsync(MfaToken).Returns(UserId);
        _twoFactorService.VerifyForLoginAsync(UserId, "recovery-xyz", true, Arg.Any<CancellationToken>()).Returns(UserId);
        _identityService.GetRolesAsync(UserId, Arg.Any<CancellationToken>()).Returns((IReadOnlyList<string>)[]);
        _jwtTokenService.CreateAccessToken(UserId, Arg.Any<IEnumerable<string>>())
            .Returns(new AccessToken("access-jwt", AccessExpires));
        _refreshTokenService.IssueAsync(UserId, Arg.Any<CancellationToken>())
            .Returns(new RefreshTokenResult("refresh-raw", Guid.NewGuid(), RefreshExpires));

        var result = await CreateHandler()
            .Handle(new TwoFactorLoginCommand(MfaToken, "recovery-xyz", IsRecoveryCode: true),
                TestContext.Current.CancellationToken);

        Assert.False(result.IsError);
        await _twoFactorService.Received(1)
            .VerifyForLoginAsync(UserId, "recovery-xyz", true, Arg.Any<CancellationToken>());
    }
}
