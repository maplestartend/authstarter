using AuthStarter.Application.Auth.ConfirmEmail;
using AuthStarter.Application.Common.Interfaces;
using ErrorOr;
using NSubstitute;

namespace AuthStarter.Application.UnitTests.Auth;

/// <summary>ConfirmEmailCommandHandler 的測試：純委派 <see cref="IIdentityService.ConfirmEmailAsync"/> 並透傳結果。</summary>
public sealed class ConfirmEmailCommandHandlerTests
{
    private static readonly Guid UserId = Guid.NewGuid();
    private const string Token = "encoded-token";

    private readonly IIdentityService _identityService = Substitute.For<IIdentityService>();

    private ConfirmEmailCommandHandler CreateHandler() => new(_identityService);

    [Fact]
    public async Task Handle_WhenConfirmSucceeds_ReturnsSuccess()
    {
        _identityService.ConfirmEmailAsync(UserId, Token, Arg.Any<CancellationToken>())
            .Returns(Result.Success);

        var result = await CreateHandler().Handle(new ConfirmEmailCommand(UserId, Token), TestContext.Current.CancellationToken);

        Assert.False(result.IsError);
    }

    [Fact]
    public async Task Handle_WhenTokenInvalid_PropagatesGenericError()
    {
        ErrorOr<Success> invalid =
            Error.Validation("auth.invalid_confirmation_token", "The confirmation link is invalid or has expired.");
        _identityService.ConfirmEmailAsync(UserId, Token, Arg.Any<CancellationToken>()).Returns(invalid);

        var result = await CreateHandler().Handle(new ConfirmEmailCommand(UserId, Token), TestContext.Current.CancellationToken);

        Assert.True(result.IsError);
        Assert.Equal("auth.invalid_confirmation_token", result.FirstError.Code);
    }
}
