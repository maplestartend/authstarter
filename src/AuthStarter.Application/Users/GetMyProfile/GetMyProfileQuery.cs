using AuthStarter.Application.Common.Messaging;
using AuthStarter.Application.Users.Common;
using ErrorOr;

namespace AuthStarter.Application.Users.GetMyProfile;

/// <summary>
/// 讀取目前登入使用者的個人資料（PII 解密後回傳）。<see cref="UserId"/> 由 controller 從 access token 帶入，
/// 不接受請求指定（一律取自權杖，防越權）。找不到使用者回 <see cref="ErrorType.NotFound"/>。
/// </summary>
/// <param name="UserId">使用者 id（取自權杖 sub）。</param>
public sealed record GetMyProfileQuery(Guid UserId) : IRequest<ErrorOr<MyProfileResponse>>;
