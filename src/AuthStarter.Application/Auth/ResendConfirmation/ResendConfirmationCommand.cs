using AuthStarter.Application.Common.Messaging;
using ErrorOr;

namespace AuthStarter.Application.Auth.ResendConfirmation;

/// <summary>
/// 重寄信箱確認信。為防列舉，<strong>無論信箱是否存在或是否已確認，一律回傳相同的通用成功訊息</strong>；
/// 只有在帳號存在且尚未確認時，背景才真的會寄出確認信。
/// </summary>
/// <param name="Email">要重寄確認信的電子郵件。</param>
public sealed record ResendConfirmationCommand(string Email) : IRequest<ErrorOr<Success>>;
