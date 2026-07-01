using AuthStarter.Application.Auth.ExternalLogin;
using AuthStarter.Application.Common.Interfaces;
using ErrorOr;
using NSubstitute;

namespace AuthStarter.Application.UnitTests.Auth;

/// <summary>
/// ExternalLoginCommandHandler 的測試：先經 port 讀出外部身分（無進行中流程→通用 401、不查 find-or-create），再把外部身分
/// 對應到本地帳號。對應成功且未啟用 2FA 時簽發一對權杖；對應成功但<strong>已啟用 2FA</strong>時改回 MFA 暫時權杖挑戰且
/// <em>不</em>簽發權杖（封死 Google 登入繞過 2FA）；find-or-create 失敗（例如信箱未驗證）時回傳其錯誤且不簽發任何東西。
/// </summary>
public sealed class ExternalLoginCommandHandlerTests
{
    private static readonly Guid UserId = Guid.NewGuid();
    private static readonly DateTimeOffset AccessExpires = new(2026, 6, 30, 12, 15, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset RefreshExpires = new(2026, 7, 7, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset MfaExpires = new(2026, 6, 30, 12, 5, 0, TimeSpan.Zero);

    private static readonly ExternalLoginDescriptor Descriptor =
        new("Google", "google-subject-123", "user@example.com", EmailVerified: true, DisplayName: "User");

    private readonly IExternalAuthService _externalAuthService = Substitute.For<IExternalAuthService>();
    private readonly ITwoFactorService _twoFactorService = Substitute.For<ITwoFactorService>();
    private readonly IJwtTokenService _jwtTokenService = Substitute.For<IJwtTokenService>();
    private readonly IRefreshTokenService _refreshTokenService = Substitute.For<IRefreshTokenService>();

    private ExternalLoginCommandHandler CreateHandler() =>
        new(_externalAuthService, _twoFactorService, _jwtTokenService, _refreshTokenService);

    private void GivenExternalLogin(ExternalLoginDescriptor? descriptor) =>
        _externalAuthService.ReadExternalLoginAsync(Arg.Any<CancellationToken>()).Returns(descriptor);

    [Fact]
    public async Task Handle_WhenNoExternalLoginInProgress_ReturnsGenericUnauthorized_AndDoesNotResolveUser()
    {
        GivenExternalLogin(null); // 無進行中的外部登入（cookie 缺漏/過期）

        var result = await CreateHandler().Handle(new ExternalLoginCommand(), TestContext.Current.CancellationToken);

        Assert.True(result.IsError);
        Assert.Equal(ErrorType.Unauthorized, result.FirstError.Type);
        Assert.Equal("external_login.failed", result.FirstError.Code);

        await _externalAuthService.DidNotReceive().FindOrCreateAsync(Arg.Any<ExternalLoginDescriptor>(), Arg.Any<CancellationToken>());
        _jwtTokenService.DidNotReceive().CreateAccessToken(Arg.Any<Guid>(), Arg.Any<IEnumerable<string>>());
    }

    [Fact]
    public async Task Handle_WhenExternalUserResolved_NoTwoFactor_IssuesTokens()
    {
        GivenExternalLogin(Descriptor);
        IReadOnlyList<string> roles = ["Admin"];
        ErrorOr<AuthenticatedUser> resolved = new AuthenticatedUser(UserId, roles);
        _externalAuthService.FindOrCreateAsync(Descriptor, Arg.Any<CancellationToken>()).Returns(resolved);
        _twoFactorService.IsEnabledAsync(UserId, Arg.Any<CancellationToken>()).Returns(false);
        _jwtTokenService.CreateAccessToken(UserId, Arg.Any<IEnumerable<string>>())
            .Returns(new AccessToken("access-jwt", AccessExpires));
        _refreshTokenService.IssueAsync(UserId, Arg.Any<CancellationToken>())
            .Returns(new RefreshTokenResult("refresh-raw", Guid.NewGuid(), RefreshExpires));

        var result = await CreateHandler().Handle(new ExternalLoginCommand(), TestContext.Current.CancellationToken);

        Assert.False(result.IsError);
        Assert.False(result.Value.RequiresTwoFactor);
        Assert.NotNull(result.Value.Tokens);
        Assert.Equal("access-jwt", result.Value.Tokens!.AccessToken);
        Assert.Equal("refresh-raw", result.Value.Tokens.RefreshToken);
        Assert.Null(result.Value.TwoFactor);
    }

    [Fact]
    public async Task Handle_WhenExternalUserResolved_TwoFactorEnabled_ReturnsChallenge_AndIssuesNoTokens()
    {
        GivenExternalLogin(Descriptor);
        IReadOnlyList<string> roles = [];
        ErrorOr<AuthenticatedUser> resolved = new AuthenticatedUser(UserId, roles);
        _externalAuthService.FindOrCreateAsync(Descriptor, Arg.Any<CancellationToken>()).Returns(resolved);
        _twoFactorService.IsEnabledAsync(UserId, Arg.Any<CancellationToken>()).Returns(true);
        _jwtTokenService.CreateTwoFactorToken(UserId).Returns(new TwoFactorToken("mfa-token", MfaExpires));

        var result = await CreateHandler().Handle(new ExternalLoginCommand(), TestContext.Current.CancellationToken);

        Assert.False(result.IsError);
        Assert.True(result.Value.RequiresTwoFactor);
        Assert.NotNull(result.Value.TwoFactor);
        Assert.Equal("mfa-token", result.Value.TwoFactor!.MfaToken);
        Assert.Equal(MfaExpires, result.Value.TwoFactor.ExpiresAt);
        Assert.Null(result.Value.Tokens);

        // 已啟用 2FA：不得簽發 access／refresh。
        _jwtTokenService.DidNotReceive().CreateAccessToken(Arg.Any<Guid>(), Arg.Any<IEnumerable<string>>());
        await _refreshTokenService.DidNotReceive().IssueAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_WhenFindOrCreateFails_PropagatesError_AndIssuesNothing()
    {
        GivenExternalLogin(Descriptor);
        ErrorOr<AuthenticatedUser> error =
            Error.Unauthorized("external_login.email_not_verified", "Email not verified.");
        _externalAuthService.FindOrCreateAsync(Descriptor, Arg.Any<CancellationToken>()).Returns(error);

        var result = await CreateHandler().Handle(new ExternalLoginCommand(), TestContext.Current.CancellationToken);

        Assert.True(result.IsError);
        Assert.Equal("external_login.email_not_verified", result.FirstError.Code);

        await _twoFactorService.DidNotReceive().IsEnabledAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>());
        _jwtTokenService.DidNotReceive().CreateAccessToken(Arg.Any<Guid>(), Arg.Any<IEnumerable<string>>());
        await _refreshTokenService.DidNotReceive().IssueAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }
}
