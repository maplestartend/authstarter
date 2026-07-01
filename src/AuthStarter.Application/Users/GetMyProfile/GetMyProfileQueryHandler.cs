using System.Globalization;
using AuthStarter.Application.Common.Interfaces;
using AuthStarter.Application.Common.Messaging;
using AuthStarter.Application.Users.Common;
using ErrorOr;

namespace AuthStarter.Application.Users.GetMyProfile;

/// <summary>
/// 讀取個人資料：經 <see cref="IUserProfileService"/> 取得帳號層級欄位與<em>加密</em>的 PII，再於本層以
/// <see cref="IFieldEncryptor"/> 解密（解密集中在 Application 用例層，與 SecureNotes 的 GetNote 一致）。
/// 出生日期以可往返的 ISO 日期字串（<c>"O"</c> = yyyy-MM-dd）編解碼。找不到使用者回 <see cref="ErrorType.NotFound"/>。
/// </summary>
internal sealed class GetMyProfileQueryHandler(
    IUserProfileService profiles,
    IFieldEncryptor fieldEncryptor) : IRequestHandler<GetMyProfileQuery, ErrorOr<MyProfileResponse>>
{
    private static readonly Error NotFound = Error.NotFound("user.not_found", "User profile not found.");

    public async Task<ErrorOr<MyProfileResponse>> Handle(GetMyProfileQuery request, CancellationToken cancellationToken)
    {
        var data = await profiles.GetProfileAsync(request.UserId, cancellationToken);
        if (data is null)
        {
            return NotFound;
        }

        var fullName = data.FullName is null
            ? null
            : fieldEncryptor.Decrypt(UserProfileFields.FullName, data.FullName);

        DateOnly? dateOfBirth = null;
        if (data.DateOfBirth is not null)
        {
            var decoded = fieldEncryptor.Decrypt(UserProfileFields.DateOfBirth, data.DateOfBirth);
            dateOfBirth = DateOnly.ParseExact(decoded, "O", CultureInfo.InvariantCulture);
        }

        return new MyProfileResponse(
            data.Email,
            fullName,
            dateOfBirth,
            data.Roles,
            data.EmailConfirmed,
            data.TwoFactorEnabled,
            data.CreatedAt,
            data.UpdatedAt);
    }
}
