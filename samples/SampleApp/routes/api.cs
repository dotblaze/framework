namespace SampleApp.Routes;

/// <summary>
/// API routes under /api, registered by app/Providers/RouteServiceProvider. They use the "api" middleware group instead
/// of "web": no CSRF check, and the "api" rate limiter (60 requests per minute per user or IP address).
/// </summary>
public static class Api
{
    public static void Map()
    {
        Route.Prefix("api").Middleware("api").Name("api.").Group(() =>
        {
            Route.Get<Controllers.Api.PostController>("/posts", c => c.Index).Name("posts.index");
            Route.Get<Controllers.Api.PostController>("/posts/{post}", c => c.Show).Name("posts.show").Middleware("cache.headers:public;max_age=60;etag");
        });
    }
}
