using FluentValidation;
using FluentValidation.Results;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.ViewFeatures;

namespace DotBlaze;

/// <summary>
/// Validated request. Use it as an action parameter; validation runs before the action.
/// On failure: redirect back with errors + old input (web) or 422 JSON (API).
/// </summary>
public abstract class FormRequest<TSelf> : IFormRequest where TSelf : FormRequest<TSelf>
{
    public abstract void Rules(RuleSet<TSelf> rules);

    /// <summary>False → 403.</summary>
    public virtual bool Authorize() => true;

    async Task<ValidationResult> IFormRequest.Validate()
    {
        var rules = new RuleSet<TSelf>();
        Rules(rules);
        return await rules.ValidateAsync((TSelf)this);
    }
}

public interface IFormRequest
{
    bool Authorize();
    Task<ValidationResult> Validate();
}

public sealed class RuleSet<T> : AbstractValidator<T>
{
    public IRuleBuilderInitial<T, TProperty> Field<TProperty>(Expression<Func<T, TProperty>> field) => RuleFor(field);
}

internal sealed class FormRequestFilter(ITempDataDictionaryFactory tempDataFactory) : IAsyncActionFilter
{
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        foreach (var request in context.ActionArguments.Values.OfType<IFormRequest>())
        {
            if (!request.Authorize())
            {
                context.Result = new StatusCodeResult(StatusCodes.Status403Forbidden);
                return;
            }

            var result = await request.Validate();
            if (result.IsValid) continue;

            var errors = result.Errors.GroupBy(e => e.PropertyName)
                .ToDictionary(g => g.Key, g => g.Select(e => e.ErrorMessage).ToArray());

            if (context.HttpContext.Request.WantsJson())
            {
                context.Result = new UnprocessableEntityObjectResult(new { message = errors.First().Value[0], errors });
                return;
            }

            var tempData = tempDataFactory.GetTempData(context.HttpContext);
            Flash.SetErrors(tempData, errors);
            Flash.SetOld(tempData, Flash.InputOf(context.HttpContext.Request));
            context.Result = new RedirectResult(RequestExtensions.PreviousUrl(context.HttpContext, "/"));
            return;
        }
        await next();
    }
}

/// <summary>Route model binding: parameter <c>Post post</c> is filled from {post}; not found → 404.</summary>
internal sealed class ModelBinderProvider : IModelBinderProvider
{
    public IModelBinder? GetBinder(ModelBinderProviderContext context) =>
        ModelJson.IsModel(context.Metadata.ModelType) ? new RouteModelBinder() : null;

    sealed class RouteModelBinder : IModelBinder
    {
        public async Task BindModelAsync(ModelBindingContext context)
        {
            var value = context.ActionContext.RouteData.Values[context.ModelName]?.ToString();
            if (string.IsNullOrEmpty(value)) return;

            var find = typeof(Model<>).MakeGenericType(context.ModelType).GetMethod("FindOrFail")!;
            var task = (Task)find.Invoke(null, [value])!;
            await task;
            context.Result = ModelBindingResult.Success(task.GetType().GetProperty("Result")!.GetValue(task));
        }
    }
}
