namespace SampleApp.Routes;

/// <summary>
/// API routes under /api, registered by app/Providers/RouteServiceProvider. They use the "api" middleware group instead
/// of "web": CSRF for cookie-authenticated writes, and the "api" rate limiter (60 requests per minute per user or IP address).
/// </summary>
public static class Api
{
    public static void Map()
    {
        Route.Prefix("api").Middleware("api").Name("api.").Group(() =>
        {
            Route.Get<Controllers.Api.PostController>("/posts", c => c.Index).Name("posts.index");
            Route.Get<Controllers.Api.PostController>("/posts/{post}", c => c.Show).Name("posts.show").Middleware("cache.headers:public;max_age=60;etag");

            // API tokens (Authorization: Bearer ...).
            Route.Post<Controllers.Api.TokenController>("/tokens", c => c.Store).Name("tokens.store").Middleware("throttle:6,1");
            Route.Middleware("auth").Group(() =>
            {
                Route.Get<Controllers.Api.TokenController>("/user", c => c.Me).Name("user");
                Route.Delete<Controllers.Api.TokenController>("/tokens/current", c => c.Destroy).Name("tokens.destroy");
                Route.Post<Controllers.Api.PostController>("/posts", c => c.Store).Name("posts.store").Middleware("abilities:posts:create");
            });
        });
    }
}
