namespace SampleApp.Middleware;

/// <summary>
/// "locale" (added to the web group in AppServiceProvider): <c>?lang=id</c> switches the language and keeps it in the
/// session; every later request (and live component update) uses it.
/// </summary>
public sealed class SetLocale : IRouteMiddleware
{
    static readonly string[] Supported = ["en", "id"];

    public async Task Handle(HttpContext context, Func<Task> next)
    {
        if (context.Request.Query["lang"].ToString() is { Length: > 0 } wanted && Supported.Contains(wanted))
            await Session.Put("locale", wanted);
        if (await Session.Get<string>("locale") is { } locale) Lang.SetLocale(locale);
        await next();
    }
}
