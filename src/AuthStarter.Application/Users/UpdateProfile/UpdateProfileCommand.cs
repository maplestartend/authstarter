using AuthStarter.Application.Common.Messaging;
using ErrorOr;

namespace AuthStarter.Application.Users.UpdateProfile;

/// <summary>
/// 更新目前登入使用者的個人資料（PII）。<strong>完整取代語意</strong>：未提供（<c>null</c>／空白）的欄位即清空。
/// PII 會在 handler 以 AES-256-GCM 加密後才落地（<c>IFieldEncryptor</c>）。<see cref="UserId"/>
/// <strong>一律由 controller 從 access token 覆寫</strong>（<c>with { UserId = GetUserId() }</c>），不接受請求主體指定。
/// </summary>
/// <param name="FullName">全名（明文；null／空白＝清空）。</param>
/// <param name="DateOfBirth">出生日期（null＝清空）。</param>
public sealed record UpdateProfileCommand(
    string? FullName,
    DateOnly? DateOfBirth) : IRequest<ErrorOr<Success>>
{
    /// <summary>使用者 id；由 controller 以 access token 的 sub 覆寫（不繫結自請求主體）。</summary>
    public Guid UserId { get; init; }
}
