using AuthStarter.Application.Common.Interfaces;
using AuthStarter.Application.Common.Pagination;
using AuthStarter.Application.Users.Common;
using AuthStarter.Application.Users.GetMyProfile;
using AuthStarter.Application.Users.ListUsers;
using AuthStarter.Application.Users.UpdateProfile;
using AuthStarter.Domain.ValueObjects;
using ErrorOr;
using NSubstitute;

namespace AuthStarter.Application.UnitTests.Users;

/// <summary>
/// Users（M9b）用例 handler 的單元測試，聚焦關鍵不變式：<strong>PII 加解密一律在 Application 用例層</strong>
/// （以正確的欄位名／AAD），blind index 在儲存與查詢時用同一把 HMAC，完整取代語意（null＝清空），
/// 以及 keyset 游標解碼把關（壞游標→400，不打到儲存層）。儲存層（<see cref="IUserProfileService"/>）以 NSubstitute 替身。
/// </summary>
public sealed class UserProfileHandlerTests
{
    private readonly IUserProfileService _profiles = Substitute.For<IUserProfileService>();
    private readonly IFieldEncryptor _fieldEncryptor = Substitute.For<IFieldEncryptor>();
    private readonly IBlindIndex _blindIndex = Substitute.For<IBlindIndex>();

    private static EncryptedField Cipher(params byte[] bytes) => EncryptedField.FromCipher(bytes);

    // ── GetMyProfile ─────────────────────────────────────────────────────────
    [Fact]
    public async Task GetMyProfile_DecryptsPii_WithCorrectFieldNames()
    {
        var userId = Guid.NewGuid();
        var encName = Cipher(1, 2, 3);
        var encDob = Cipher(4, 5, 6);
        _profiles.GetProfileAsync(userId, Arg.Any<CancellationToken>()).Returns(new UserProfileData(
            "user@example.com", encName, encDob, ["Admin"], EmailConfirmed: true, TwoFactorEnabled: false,
            CreatedAt: DateTimeOffset.UnixEpoch, UpdatedAt: DateTimeOffset.UnixEpoch));
        _fieldEncryptor.Decrypt(UserProfileFields.FullName, encName).Returns("Ada Lovelace");
        _fieldEncryptor.Decrypt(UserProfileFields.DateOfBirth, encDob).Returns("1815-12-10");

        var result = await new GetMyProfileQueryHandler(_profiles, _fieldEncryptor)
            .Handle(new GetMyProfileQuery(userId), TestContext.Current.CancellationToken);

        Assert.False(result.IsError);
        Assert.Equal("user@example.com", result.Value.Email);
        Assert.Equal("Ada Lovelace", result.Value.FullName);
        Assert.Equal(new DateOnly(1815, 12, 10), result.Value.DateOfBirth);
        Assert.Contains("Admin", result.Value.Roles);
    }

    [Fact]
    public async Task GetMyProfile_NullPii_StaysNull_AndDoesNotDecrypt()
    {
        var userId = Guid.NewGuid();
        _profiles.GetProfileAsync(userId, Arg.Any<CancellationToken>()).Returns(new UserProfileData(
            "u@example.com", FullName: null, DateOfBirth: null, Roles: [], EmailConfirmed: true,
            TwoFactorEnabled: false, CreatedAt: DateTimeOffset.UnixEpoch, UpdatedAt: DateTimeOffset.UnixEpoch));

        var result = await new GetMyProfileQueryHandler(_profiles, _fieldEncryptor)
            .Handle(new GetMyProfileQuery(userId), TestContext.Current.CancellationToken);

        Assert.False(result.IsError);
        Assert.Null(result.Value.FullName);
        Assert.Null(result.Value.DateOfBirth);
        _fieldEncryptor.DidNotReceive().Decrypt(Arg.Any<string>(), Arg.Any<EncryptedField>());
    }

    [Fact]
    public async Task GetMyProfile_UserNotFound_ReturnsNotFound()
    {
        _profiles.GetProfileAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns((UserProfileData?)null);

        var result = await new GetMyProfileQueryHandler(_profiles, _fieldEncryptor)
            .Handle(new GetMyProfileQuery(Guid.NewGuid()), TestContext.Current.CancellationToken);

        Assert.True(result.IsError);
        Assert.Equal(ErrorType.NotFound, result.FirstError.Type);
        Assert.Equal("user.not_found", result.FirstError.Code);
    }

    // ── UpdateProfile ────────────────────────────────────────────────────────
    [Fact]
    public async Task UpdateProfile_EncryptsPii_AndComputesNameBlindIndex_WithCorrectFieldNames()
    {
        var userId = Guid.NewGuid();
        var encName = Cipher(9);
        var encDob = Cipher(8);
        var bi = new byte[] { 7, 7 };
        _fieldEncryptor.Encrypt(UserProfileFields.FullName, "Ada Lovelace").Returns(encName);
        _fieldEncryptor.Encrypt(UserProfileFields.DateOfBirth, "1815-12-10").Returns(encDob);
        _blindIndex.Compute("Ada Lovelace").Returns(bi);
        _profiles.UpdateProfileAsync(userId, Arg.Any<UserProfileUpdate>(), Arg.Any<CancellationToken>())
            .Returns(Result.Success);

        var command = new UpdateProfileCommand("  Ada Lovelace  ", new DateOnly(1815, 12, 10)) { UserId = userId };
        var result = await CreateUpdateHandler().Handle(command, TestContext.Current.CancellationToken);

        Assert.False(result.IsError);
        // 加密用修剪後的姓名與正確欄位名；blind index 也用修剪後姓名（與 HmacBlindIndex 正規化一致）。
        _fieldEncryptor.Received(1).Encrypt(UserProfileFields.FullName, "Ada Lovelace");
        _blindIndex.Received(1).Compute("Ada Lovelace");
        await _profiles.Received(1).UpdateProfileAsync(
            userId,
            Arg.Is<UserProfileUpdate>(u => u.FullName == encName && u.FullNameBlindIndex == bi && u.DateOfBirth == encDob),
            Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task UpdateProfile_BlankName_ClearsNameAndBlindIndex_AndDoesNotEncryptOrIndex(string? name)
    {
        var userId = Guid.NewGuid();
        _profiles.UpdateProfileAsync(userId, Arg.Any<UserProfileUpdate>(), Arg.Any<CancellationToken>())
            .Returns(Result.Success);

        var command = new UpdateProfileCommand(name, DateOfBirth: null) { UserId = userId };
        var result = await CreateUpdateHandler().Handle(command, TestContext.Current.CancellationToken);

        Assert.False(result.IsError);
        _fieldEncryptor.DidNotReceive().Encrypt(UserProfileFields.FullName, Arg.Any<string>());
        _blindIndex.DidNotReceive().Compute(Arg.Any<string>());
        await _profiles.Received(1).UpdateProfileAsync(
            userId,
            Arg.Is<UserProfileUpdate>(u => u.FullName == null && u.FullNameBlindIndex == null && u.DateOfBirth == null),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task UpdateProfile_PropagatesNotFoundFromStore()
    {
        var userId = Guid.NewGuid();
        _profiles.UpdateProfileAsync(userId, Arg.Any<UserProfileUpdate>(), Arg.Any<CancellationToken>())
            .Returns(Error.NotFound("user.not_found", "User profile not found."));

        var result = await CreateUpdateHandler()
            .Handle(new UpdateProfileCommand("X", null) { UserId = userId }, TestContext.Current.CancellationToken);

        Assert.True(result.IsError);
        Assert.Equal(ErrorType.NotFound, result.FirstError.Type);
    }

    // ── ListUsers ──────────────────────────────────────────────────────────────
    [Fact]
    public async Task ListUsers_NoFilter_PassesNullBlindIndex_AndDoesNotCompute()
    {
        _profiles.ListUsersAsync(null, 20, null, Arg.Any<CancellationToken>())
            .Returns(new KeysetPage<UserSummary>([], null));

        var result = await CreateListHandler()
            .Handle(new ListUsersQuery(Cursor: null, Limit: 20, FullName: null), TestContext.Current.CancellationToken);

        Assert.False(result.IsError);
        _blindIndex.DidNotReceive().Compute(Arg.Any<string>());
        await _profiles.Received(1).ListUsersAsync(null, 20, null, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ListUsers_WithNameFilter_ComputesBlindIndex_AndPassesIt()
    {
        var bi = new byte[] { 1, 2, 3 };
        _blindIndex.Compute("Ada").Returns(bi);
        _profiles.ListUsersAsync(null, 20, bi, Arg.Any<CancellationToken>())
            .Returns(new KeysetPage<UserSummary>([], null));

        var result = await CreateListHandler()
            .Handle(new ListUsersQuery(Cursor: null, Limit: 20, FullName: "Ada"), TestContext.Current.CancellationToken);

        Assert.False(result.IsError);
        _blindIndex.Received(1).Compute("Ada");
        await _profiles.Received(1).ListUsersAsync(null, 20, bi, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ListUsers_ValidCursor_IsDecodedAndPassed()
    {
        var createdAt = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var id = Guid.NewGuid();
        var cursor = new KeysetCursor(createdAt, id).Encode();
        _profiles.ListUsersAsync(Arg.Any<KeysetCursor>(), 20, null, Arg.Any<CancellationToken>())
            .Returns(new KeysetPage<UserSummary>([], null));

        var result = await CreateListHandler()
            .Handle(new ListUsersQuery(cursor, 20, null), TestContext.Current.CancellationToken);

        Assert.False(result.IsError);
        await _profiles.Received(1).ListUsersAsync(
            Arg.Is<KeysetCursor>(c => c.CreatedAt == createdAt && c.Id == id), 20, null, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ListUsers_MalformedCursor_ReturnsValidationError_AndDoesNotHitStore()
    {
        var result = await CreateListHandler()
            .Handle(new ListUsersQuery("not-a-valid-cursor", 20, null), TestContext.Current.CancellationToken);

        Assert.True(result.IsError);
        Assert.Equal(ErrorType.Validation, result.FirstError.Type);
        Assert.Equal("user.invalid_cursor", result.FirstError.Code);
        await _profiles.DidNotReceive().ListUsersAsync(
            Arg.Any<KeysetCursor?>(), Arg.Any<int>(), Arg.Any<byte[]?>(), Arg.Any<CancellationToken>());
    }

    private UpdateProfileCommandHandler CreateUpdateHandler() => new(_fieldEncryptor, _blindIndex, _profiles);

    private ListUsersQueryHandler CreateListHandler() => new(_profiles, _blindIndex);
}
