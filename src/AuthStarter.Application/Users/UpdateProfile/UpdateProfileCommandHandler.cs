using System.Globalization;
using AuthStarter.Application.Common.Interfaces;
using AuthStarter.Application.Common.Messaging;
using AuthStarter.Application.Users.Common;
using AuthStarter.Domain.ValueObjects;
using ErrorOr;

namespace AuthStarter.Application.Users.UpdateProfile;

/// <summary>
/// 更新個人資料：在本層以 <see cref="IFieldEncryptor"/> 將 PII 加密成不透明的 <see cref="EncryptedField"/>（AAD 綁定欄位名），
/// 並以 <see cref="IBlindIndex"/> 計算姓名的 blind index（供管理員精確查詢），再交由 <see cref="IUserProfileService"/> 持久化
/// （實作只見密文、永不接觸明文）。加密與 blind index 計算<strong>都發生在 Application 用例層</strong>。
/// 完整取代語意：null／空白的欄位連同其 blind index 一併清空。出生日期以可往返的 ISO 日期字串編碼後加密。
/// </summary>
internal sealed class UpdateProfileCommandHandler(
    IFieldEncryptor fieldEncryptor,
    IBlindIndex blindIndex,
    IUserProfileService profiles) : IRequestHandler<UpdateProfileCommand, ErrorOr<Success>>
{
    public async Task<ErrorOr<Success>> Handle(UpdateProfileCommand request, CancellationToken cancellationToken)
    {
        // 視空白為「未提供」→ 清空。trim 後計算 blind index，與 HmacBlindIndex 的正規化（Trim+ToUpper）一致。
        var trimmedName = string.IsNullOrWhiteSpace(request.FullName) ? null : request.FullName.Trim();

        EncryptedField? encryptedName = null;
        byte[]? nameBlindIndex = null;
        if (trimmedName is not null)
        {
            encryptedName = fieldEncryptor.Encrypt(UserProfileFields.FullName, trimmedName);
            nameBlindIndex = blindIndex.Compute(trimmedName);
        }

        EncryptedField? encryptedDob = null;
        if (request.DateOfBirth is { } dob)
        {
            encryptedDob = fieldEncryptor.Encrypt(
                UserProfileFields.DateOfBirth, dob.ToString("O", CultureInfo.InvariantCulture));
        }

        var update = new UserProfileUpdate(encryptedName, nameBlindIndex, encryptedDob);
        return await profiles.UpdateProfileAsync(request.UserId, update, cancellationToken);
    }
}
