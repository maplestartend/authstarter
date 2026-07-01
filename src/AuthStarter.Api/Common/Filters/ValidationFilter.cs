using FluentValidation;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace AuthStarter.Api.Common.Filters;

/// <summary>
/// 在進入 action 之前，對每個 action 參數解析其對應的 FluentValidation <see cref="IValidator{T}"/> 並執行驗證；
/// 任何驗證失敗即短路回傳 RFC 9457 的 <c>ValidationProblemDetails</c>（400），不進入 handler。
/// 採<strong>手動接線</strong>（而非已棄用的 auto-validation pipeline）：validators 註冊於 Application DI，
/// 此 filter 全域掛在 MVC 管線（見 <c>Program.cs</c> 的 <c>AddControllers</c>）。沒有對應 validator 的參數會被略過。
/// </summary>
internal sealed class ValidationFilter(ProblemDetailsFactory problemDetailsFactory) : IAsyncActionFilter
{
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var services = context.HttpContext.RequestServices;
        ModelStateDictionary? modelState = null;

        foreach (var argument in context.ActionArguments.Values)
        {
            if (argument is null)
            {
                continue;
            }

            // 依參數的執行期型別取得 IValidator<該型別>；未註冊則略過此參數。
            var validatorType = typeof(IValidator<>).MakeGenericType(argument.GetType());
            if (services.GetService(validatorType) is not IValidator validator)
            {
                continue;
            }

            var result = await validator.ValidateAsync(
                new ValidationContext<object>(argument), context.HttpContext.RequestAborted);
            if (result.IsValid)
            {
                continue;
            }

            modelState ??= new ModelStateDictionary();
            foreach (var failure in result.Errors)
            {
                modelState.AddModelError(failure.PropertyName, failure.ErrorMessage);
            }
        }

        if (modelState is { IsValid: false })
        {
            // 與 ApiControllerBase.ValidationProblem 走相同的工廠，產生一致的 RFC 9457 回應。
            var problemDetails = problemDetailsFactory.CreateValidationProblemDetails(context.HttpContext, modelState);
            context.Result = new ObjectResult(problemDetails) { StatusCode = problemDetails.Status };
            return;
        }

        await next();
    }
}
