using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.ViewFeatures;

namespace DotBlaze;

/// <summary>Runs first on every MVC request and expires the previous request's flash data (see <see cref="Flash.ExpirePrevious"/>).</summary>
internal sealed class FlashFilter(ITempDataDictionaryFactory factory) : IResourceFilter
{
    public void OnResourceExecuting(ResourceExecutingContext context) => Flash.ExpirePrevious(factory.GetTempData(context.HttpContext));
    public void OnResourceExecuted(ResourceExecutedContext context) { }
}
