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
        var precognition = Precognition.Of(context.HttpContext);
        foreach (var request in context.ActionArguments.Values.OfType<IFormRequest>())
        {
            if (!request.Authorize())
            {
                context.Result = new StatusCodeResult(StatusCodes.Status403Forbidden);
                return;
            }

            var result = await request.Validate();
            var json = precognition?.Active == true || context.HttpContext.Request.WantsJson();
            // A value that could not be read is an error too, even when no rule complains about its absence.
            var errors = precognition is not null && (json || result.IsValid)
                ? precognition.Errors(context.HttpContext, result.Errors.Select(e => (e.PropertyName, e.ErrorMessage)))
                : result.Errors.GroupBy(e => e.PropertyName).ToDictionary(g => g.Key, g => g.Select(e => e.ErrorMessage).ToArray());
            if (errors.Count == 0) continue;

            if (json)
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
        if (precognition?.Active == true)
        {
            context.HttpContext.Response.Headers["Precognition-Success"] = "true";
            context.Result = new NoContentResult();
            return;
        }
        await next();
    }
}

/// <summary>Route model binding: parameter <c>Post post</c> is filled from {post}; not found → 404.</summary>
internal sealed class ModelBinderProvider : IModelBinderProvider
{
    public IModelBinder? GetBinder(ModelBinderProviderContext context)
    {
        if (ModelJson.IsModel(context.Metadata.ModelType)) return new RouteModelBinder();
        // Form requests read a JSON body too (like Laravel's input), and form fields or the query string otherwise.
        if (IsFormRequest(context.Metadata.ModelType) && context.BindingInfo.BindingSource is null
            && new Microsoft.AspNetCore.Mvc.ModelBinding.Binders.ComplexObjectModelBinderProvider().GetBinder(context) is { } fallback)
            return new JsonOrFormBinder(fallback);
        return null;
    }

    static bool IsFormRequest(Type type)
    {
        for (var b = type.BaseType; b is not null; b = b.BaseType)
            if (b.IsGenericType && b.GetGenericTypeDefinition() == typeof(FormRequest<>)) return true;
        return false;
    }

    sealed class JsonOrFormBinder(IModelBinder fallback) : IModelBinder
    {
        public async Task BindModelAsync(ModelBindingContext context)
        {
            var request = context.HttpContext.Request;
            if (!request.HasJsonContentType()) { await fallback.BindModelAsync(context); return; }
            try
            {
                if (Precognition.Of(context.HttpContext) is not null)
                {
                    var body = await System.Text.Json.Nodes.JsonNode.ParseAsync(request.Body);
                    context.Result = ModelBindingResult.Success(Precognition.Read(context.HttpContext, body, context.ModelType) ?? Activator.CreateInstance(context.ModelType));
                    return;
                }
                var model = await System.Text.Json.JsonSerializer.DeserializeAsync(request.Body, context.ModelType, System.Text.Json.JsonSerializerOptions.Web);
                context.Result = ModelBindingResult.Success(model ?? Activator.CreateInstance(context.ModelType));
            }
            catch (System.Text.Json.JsonException e)
            {
                context.ModelState.AddModelError(context.ModelName, "The request body is not valid JSON: " + e.Message);
                context.Result = ModelBindingResult.Success(Activator.CreateInstance(context.ModelType));
            }
        }
    }

    sealed class RouteModelBinder : IModelBinder
    {
        public async Task BindModelAsync(ModelBindingContext context)
        {
            var value = context.ActionContext.RouteData.Values[context.ModelName]?.ToString();
            if (string.IsNullOrEmpty(value)) return;

            var route = context.HttpContext.GetEndpoint()?.Metadata.GetMetadata<RouteDefinition>();
            if (route is not null && route.Bindings.TryGetValue(context.ModelName, out var binding))
            {
                context.Result = ModelBindingResult.Success(await binding.Find(value));
                return;
            }

            var find = typeof(Model<>).MakeGenericType(context.ModelType).GetMethod("FindOrFail")!;
            var task = (Task)find.Invoke(null, [value])!;
            await task;
            context.Result = ModelBindingResult.Success(task.GetType().GetProperty("Result")!.GetValue(task));
        }
    }
}
