using AuthStarter.Application.Auth.Passkey.ListPasskeys;
using AuthStarter.Application.Auth.Passkey.LoginBegin;
using AuthStarter.Application.Auth.Passkey.LoginComplete;
using AuthStarter.Application.Auth.Passkey.RegisterBegin;
using AuthStarter.Application.Auth.Passkey.RegisterComplete;
using AuthStarter.Application.Auth.Passkey.RemovePasskey;
using AuthStarter.Application.Auth.Passkey.RenamePasskey;
using AuthStarter.Application.Common.Interfaces;
using ErrorOr;
using NSubstitute;

namespace AuthStarter.Application.UnitTests.Auth;

/// <summary>
/// Passkey handler 的測試：begin/register/list/rename/remove 純委派 <see cref="IPasskeyService"/>；
/// LoginComplete 則協調——assertion 通過才簽發一對權杖，失敗回通用錯誤且不簽發。
/// </summary>
public sealed class PasskeyHandlerTests
{
    private static readonly Guid UserId = Guid.NewGuid();

    private readonly IPasskeyService _passkeyService = Substitute.For<IPasskeyService>();

    [Fact]
    public async Task RegisterBegin_DelegatesAndReturnsOptionsJson()
    {
        _passkeyService.CreateRegistrationOptionsAsync(UserId, Arg.Any<CancellationToken>())
            .Returns(ErrorOrFactory.From("{\"challenge\":\"abc\"}"));

        var result = await new BeginPasskeyRegistrationCommandHandler(_passkeyService)
            .Handle(new BeginPasskeyRegistrationCommand(UserId), TestContext.Current.CancellationToken);

        Assert.False(result.IsError);
        Assert.Contains("challenge", result.Value);
    }

    [Fact]
    public async Task RegisterBegin_WhenUserNotFound_PropagatesError()
    {
        _passkeyService.CreateRegistrationOptionsAsync(UserId, Arg.Any<CancellationToken>())
            .Returns(Error.NotFound("passkey.user_not_found", "..."));

        var result = await new BeginPasskeyRegistrationCommandHandler(_passkeyService)
            .Handle(new BeginPasskeyRegistrationCommand(UserId), TestContext.Current.CancellationToken);

        Assert.True(result.IsError);
        Assert.Equal(ErrorType.NotFound, result.FirstError.Type);
    }

    [Fact]
    public async Task RegisterComplete_DelegatesWithName()
    {
        _passkeyService.CompleteRegistrationAsync(UserId, "cred", "my key", Arg.Any<CancellationToken>())
            .Returns(Result.Success);

        var result = await new CompletePasskeyRegistrationCommandHandler(_passkeyService)
            .Handle(new CompletePasskeyRegistrationCommand(UserId, "cred", "my key"), TestContext.Current.CancellationToken);

        Assert.False(result.IsError);
    }

    [Fact]
    public async Task LoginBegin_DelegatesAndReturnsOptionsJson()
    {
        _passkeyService.CreateLoginOptionsAsync("user@example.com", Arg.Any<CancellationToken>())
            .Returns("{\"challenge\":\"xyz\"}");

        var json = await new BeginPasskeyLoginCommandHandler(_passkeyService)
            .Handle(new BeginPasskeyLoginCommand("user@example.com"), TestContext.Current.CancellationToken);

        Assert.Contains("challenge", json);
    }

    [Fact]
    public async Task List_DelegatesAndWraps()
    {
        IReadOnlyList<PasskeySummary> summaries =
            [new PasskeySummary("Y3JlZA", "phone", DateTimeOffset.UtcNow, IsBackedUp: true)];
        _passkeyService.ListAsync(UserId, Arg.Any<CancellationToken>()).Returns(summaries);

        var response = await new ListPasskeysQueryHandler(_passkeyService)
            .Handle(new ListPasskeysQuery(UserId), TestContext.Current.CancellationToken);

        Assert.Single(response.Passkeys);
        Assert.Equal("phone", response.Passkeys[0].Name);
    }

    [Fact]
    public async Task Rename_Delegates()
    {
        _passkeyService.RenameAsync(UserId, "Y3JlZA", "new", Arg.Any<CancellationToken>()).Returns(Result.Success);

        var result = await new RenamePasskeyCommandHandler(_passkeyService)
            .Handle(new RenamePasskeyCommand(UserId, "Y3JlZA", "new"), TestContext.Current.CancellationToken);

        Assert.False(result.IsError);
    }

    [Fact]
    public async Task Remove_Delegates()
    {
        _passkeyService.RemoveAsync(UserId, "Y3JlZA", Arg.Any<CancellationToken>()).Returns(Result.Success);

        var result = await new RemovePasskeyCommandHandler(_passkeyService)
            .Handle(new RemovePasskeyCommand(UserId, "Y3JlZA"), TestContext.Current.CancellationToken);

        Assert.False(result.IsError);
    }

    // ── LoginComplete 協調 ────────────────────────────────────────────────────
    [Fact]
    public async Task LoginComplete_WhenAssertionValid_IssuesTokens()
    {
        var identityService = Substitute.For<IIdentityService>();
        var jwtTokenService = Substitute.For<IJwtTokenService>();
        var refreshTokenService = Substitute.For<IRefreshTokenService>();

        _passkeyService.CompleteLoginAsync("cred", Arg.Any<CancellationToken>()).Returns(ErrorOrFactory.From(UserId));
        identityService.GetRolesAsync(UserId, Arg.Any<CancellationToken>()).Returns((IReadOnlyList<string>)["Admin"]);
        jwtTokenService.CreateAccessToken(UserId, Arg.Any<IEnumerable<string>>())
            .Returns(new AccessToken("access-jwt", DateTimeOffset.UtcNow.AddMinutes(15)));
        refreshTokenService.IssueAsync(UserId, Arg.Any<CancellationToken>())
            .Returns(new RefreshTokenResult("refresh-raw", Guid.NewGuid(), DateTimeOffset.UtcNow.AddDays(7)));

        var handler = new CompletePasskeyLoginCommandHandler(
            _passkeyService, identityService, jwtTokenService, refreshTokenService);
        var result = await handler.Handle(
            new CompletePasskeyLoginCommand("cred"), TestContext.Current.CancellationToken);

        Assert.False(result.IsError);
        Assert.Equal("access-jwt", result.Value.AccessToken);
        Assert.Equal("refresh-raw", result.Value.RefreshToken);
        jwtTokenService.Received(1).CreateAccessToken(UserId, Arg.Is<IEnumerable<string>>(r => r.Contains("Admin")));
    }

    [Fact]
    public async Task LoginComplete_WhenAssertionFails_ReturnsError_AndIssuesNothing()
    {
        var identityService = Substitute.For<IIdentityService>();
        var jwtTokenService = Substitute.For<IJwtTokenService>();
        var refreshTokenService = Substitute.For<IRefreshTokenService>();

        _passkeyService.CompleteLoginAsync("cred", Arg.Any<CancellationToken>())
            .Returns(Error.Unauthorized("passkey.invalid_assertion", "..."));

        var handler = new CompletePasskeyLoginCommandHandler(
            _passkeyService, identityService, jwtTokenService, refreshTokenService);
        var result = await handler.Handle(
            new CompletePasskeyLoginCommand("cred"), TestContext.Current.CancellationToken);

        Assert.True(result.IsError);
        Assert.Equal("passkey.invalid_assertion", result.FirstError.Code);
        jwtTokenService.DidNotReceive().CreateAccessToken(Arg.Any<Guid>(), Arg.Any<IEnumerable<string>>());
        await refreshTokenService.DidNotReceive().IssueAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }
}
