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
            Route.Get<Controllers.Api.JsonApiPostController>("/json/posts", c => c.Index).Name("json.posts.index");
            Route.Get<Controllers.Api.JsonApiPostController>("/json/posts/{post}", c => c.Show).Name("json.posts.show");

            if (Config.Get<string>("app.env") == "Testing")
            {
                Route.Middleware("auth").Group(() =>
                {
                    Route.Version(1, () => Route.Get<Controllers.Api.PostController>("/mine", c => c.Mine).Name("mine"),
                        sunset: new DateTimeOffset(2030, 1, 1, 0, 0, 0, TimeSpan.Zero), successor: "/api/v2/mine");
                    Route.Version(2, () => Route.Get<Controllers.Api.PostController>("/mine", c => c.Mine).Name("mine"));
                });
                Route.Prefix("errors").Group(() => Route.Fallback());
            }

            Route.AliasMiddleware<Controllers.Api.DocumentReplay>("document-replay");
            Route.Middleware("auth").Group(() =>
            {
                const string path = "/teams/{teamId}/documents";
                Route.Version(1, () =>
                {
                    Route.Get<Controllers.Api.DocumentsController>(path, c => c.Index).Name("documents.index");
                    Route.Post<Controllers.Api.DocumentsController>(path, c => c.Submit).Name("documents.submit").Middleware("document-replay");
                });
                Route.Version(2, () => Route.Get<Controllers.Api.DocumentsController>(path, c => c.Details).Name("documents.index"));
            });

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
