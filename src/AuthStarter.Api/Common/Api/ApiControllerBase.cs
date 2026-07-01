using System.Security.Claims;
using AuthStarter.Api.Common.Http;
using ErrorOr;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace AuthStarter.Api.Common.Api;

/// <summary>
/// 所有 controller 的基底類別。將 <see cref="ErrorOr{T}"/> 結果轉換為成功的回應內容，
/// 或是一致的 RFC 9457 problem 回應，並把領域中的
/// <see cref="ErrorType"/> 對應到正確的 HTTP 狀態碼。
/// </summary>
[ApiController]
public abstract class ApiControllerBase : ControllerBase
{
    /// <summary>將錯誤清單對應為 problem 回應（當所有錯誤都是驗證錯誤時，回傳 ValidationProblem）。</summary>
    protected IActionResult Problem(IReadOnlyList<Error> errors)
    {
        if (errors.Count == 0)
        {
            return Problem();
        }

        if (errors.All(error => error.Type == ErrorType.Validation))
        {
            return ValidationProblem(errors);
        }

        return Problem(errors[0]);
    }

    private IActionResult Problem(Error error)
    {
        var statusCode = error.Type switch
        {
            ErrorType.Validation => StatusCodes.Status400BadRequest,
            ErrorType.Unauthorized => StatusCodes.Status401Unauthorized,
            ErrorType.Forbidden => StatusCodes.Status403Forbidden,
            ErrorType.NotFound => StatusCodes.Status404NotFound,
            ErrorType.Conflict => StatusCodes.Status409Conflict,
            _ => StatusCodes.Status500InternalServerError,
        };

        return Problem(statusCode: statusCode, title: error.Description, type: ProblemType(statusCode));
    }

    private IActionResult ValidationProblem(IReadOnlyList<Error> errors)
    {
        var modelState = new ModelStateDictionary();
        foreach (var error in errors)
        {
            modelState.AddModelError(error.Code, error.Description);
        }

        return ValidationProblem(modelState);
    }

    private protected string CorrelationId =>
        HttpContext.Items.TryGetValue(CorrelationIdMiddleware.HeaderName, out var value) && value is string id
            ? id
            : string.Empty;

    /// <summary>
    /// 取得目前已驗證使用者的 id（取自 access token 的 <c>sub</c> claim；驗章設定 NameClaimType=sub）。
    /// 僅供 <c>[Authorize]</c> 端點使用——userId <strong>一律取自權杖</strong>，絕不信任請求主體提供的 id，以防越權。
    /// </summary>
    private protected Guid GetUserId() =>
        Guid.TryParse(User.FindFirstValue("sub"), out var userId) ? userId : Guid.Empty;

    private static string ProblemType(int statusCode) =>
        $"https://developer.mozilla.org/en-US/docs/Web/HTTP/Status/{statusCode}";
}
