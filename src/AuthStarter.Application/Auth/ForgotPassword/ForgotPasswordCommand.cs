using AuthStarter.Application.Common.Messaging;
using ErrorOr;

namespace AuthStarter.Application.Auth.ForgotPassword;

/// <summary>
/// 發起密碼重設。為防列舉，<strong>無論信箱是否存在或是否已確認，一律回傳相同的通用成功訊息</strong>；
/// 只有在帳號存在且信箱已確認時，背景才真的會寄出重設信。
/// </summary>
/// <param name="Email">要寄送密碼重設連結的電子郵件。</param>
public sealed record ForgotPasswordCommand(string Email) : IRequest<ErrorOr<Success>>;
