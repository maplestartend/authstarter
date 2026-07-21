using AuthStarter.Application.Common.Interfaces;
using AuthStarter.Application.Common.Messaging;
using ErrorOr;

namespace AuthStarter.Application.Auth.Register;

/// <summary>
/// 委派 <see cref="IIdentityService"/> 建立帳號，建立成功後寄出信箱確認信（<see cref="IAccountEmailSender"/>，
/// 盡力而為）。<strong>反列舉（anti-enumeration）</strong>：信箱已存在時，回傳與成功<em>完全相同</em>的結果，
/// 且<em>不</em>另外建立帳號或寄信，不讓攻擊者藉由回應差異判斷某信箱是否已註冊。密碼複雜度之類的輸入錯誤
/// （與帳號是否存在無關）則照常回傳，因為它們不洩漏帳號的存在與否。
/// </summary>
/// <remarks>
/// 註：此處等化的是<em>回應內容</em>。回應<em>時間</em>仍可能因「建立新帳號（雜湊+寫入）」與「信箱重複（提早失敗）」
/// 而略有差異；此殘留風險由認證端點的限流緩解。寄信已改為<strong>持久化 outbox</strong>（請求路徑只做
/// 一筆加密後的 INSERT、實際送出在背景 dispatcher），把「同步 SMTP」的秒級差異壓成毫秒級的入列成本——
/// 差異縮小但未完全消除；失敗只記錄、不影響註冊結果。
/// </remarks>
internal sealed class RegisterCommandHandler(
    IIdentityService identityService,
    IAccountEmailSender accountEmailSender) : IRequestHandler<RegisterCommand, ErrorOr<Success>>
{
    public async Task<ErrorOr<Success>> Handle(RegisterCommand request, CancellationToken cancellationToken)
    {
        var result = await identityService.RegisterAsync(request.Email, request.Password, cancellationToken);

        // 信箱已存在 → 視為成功（回傳通用結果）、不寄信，防列舉。
        if (result.IsError && result.FirstError.Code == "identity.duplicate_email")
        {
            return Result.Success;
        }

        if (result.IsError)
        {
            return result.Errors;
        }

        // 帳號建立成功：寄出信箱確認信（盡力而為——SMTP 故障不應讓「帳號已建立」變成失敗回應）。
        var ticket = await identityService.CreateEmailConfirmationTokenAsync(request.Email, cancellationToken);
        if (ticket is not null)
        {
            await accountEmailSender.SendEmailConfirmationAsync(ticket, cancellationToken);
        }

        return Result.Success;
    }
}
