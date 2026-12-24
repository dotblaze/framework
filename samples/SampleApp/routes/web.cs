using SampleApp.Controllers;

namespace SampleApp.Routes;

/// <summary>Web routes, registered by app/Providers/RouteServiceProvider.</summary>
public static class Web
{
    public static void Map()
    {
        if (Config.Get<string>("app.env") is "Development" or "Testing")
        {
            Route.Get<HomeController>("/_playground", c => c.Playground).Middleware("auth", "verified");
            Route.Middleware("auth", "verified").Group(() =>
            {
                Route.Get<ToolsController>("/tools/{module}", c => c.Module);
                const string tools = "/_tools/{teamId}";
                Route.Get<ToolsController>(tools, c => c.Show);
                Route.Get<ToolsController>(tools + "/media", c => c.Media);
                Route.Post<ToolsController>(tools + "/media", c => c.Upload);
                Route.Get<ToolsController>(tools + "/media/{id}", c => c.Download);
                Route.Post<ToolsController>(tools + "/comments", c => c.Comment);
                Route.Get<ToolsController>(tools + "/schema", c => c.Schema);
                Route.Post<ToolsController>(tools + "/schema", c => c.Publish);
                Route.Post<ToolsController>(tools + "/answers", c => c.Submit);
                Route.Get<ToolsController>(tools + "/answers/{id}", c => c.Answer);
                Route.Get<ToolsController>(tools + "/grid", c => c.Window);
                Route.Post<ToolsController>(tools + "/grid", c => c.Paste);
                Route.Post<ToolsController>(tools + "/rules", c => c.Rules);
                Route.Get<SupportController>("/_support/{teamId}", c => c.Show);
                Route.Post<SupportController>("/_support/{teamId}/start", c => c.Start);
                Route.Post<SupportController>("/_support/{teamId}/end", c => c.End);
                Route.Get<VisitController>("/_visit/{client}", c => c.Index);
                Route.Post<VisitController>("/_visit/save", c => c.Save);
            });
        }
        Route.Get<HomeController>("/", c => c.Index).Name("home");
        Route.Get<HomeController>("/ui", c => c.Ui).Name("ui");
        if (Config.Get<string>("app.env") == "Testing")
        {
            Route.Get<HomeController>("/_testing/live-features", c => c.LiveFeatures);
            Route.Post<PrecognitionController>("/_testing/precognition", c => c.Store).Middleware("precognitive");
            Route.Get<GuardController>("/_testing/who", c => c.Who);
            Route.Get<GuardController>("/_testing/staff", c => c.Who).Middleware("auth:staff");
            Route.Get<GuardController>("/_testing/either", c => c.Who).Middleware("auth:staff,web");
            Route.Post<GuardController>("/_testing/staff/login", c => c.Login).Middleware("guest:staff");
            Route.Post<GuardController>("/_testing/staff/logout", c => c.Logout).Middleware("auth:staff");
            Route.Post<GuardController>("/_testing/staff/devices", c => c.Devices).Middleware("auth:staff");
            Route.Post<GuardController>("/_testing/devices", c => c.Devices).Middleware("auth");
            Route.Post<GuardController>("/_testing/staff/challenge", c => c.StartChallenge).Middleware("auth:staff");
            Route.Get<GuardController>("/_testing/challenged", c => c.Challenged);
        }

        // Passkeys: the endpoints of DotBlaze.Passkeys, and a page to log in with one.
        DotBlaze.Passkeys.Passkeys.Routes();
        Route.Get<PasskeyLoginController>("/login/passkey", c => c.Show).Name("login.passkey").Middleware("guest");

        Route.Middleware("auth", "verified").Group(() =>
        {
            Route.Get<HomeController>("/components", c => c.Components).Name("components");
            Route.Resource<PostController>("/posts", parameter: "post");

            Route.Get<NotificationController>("/notifications", c => c.Index).Name("notifications.index");
            Route.Post<NotificationController>("/notifications/read", c => c.MarkAllRead).Name("notifications.read");

            // Sensitive: the password is asked again (at most every 3 hours).
            Route.Get<AccountController>("/settings", c => c.Show).Name("settings").Middleware("password.confirm");
            Route.Delete<AccountController>("/settings/account", c => c.Destroy).Name("account.destroy").Middleware("password.confirm");
            Route.Middleware("password.confirm").Group(() =>
            {
                Route.Post<TwoFactorController>("/settings/two-factor", c => c.Enable).Name("two-factor.enable");
                Route.Post<TwoFactorController>("/settings/two-factor/confirm", c => c.Confirm).Name("two-factor.confirm");
                Route.Post<TwoFactorController>("/settings/two-factor/recovery-codes", c => c.RecoveryCodes).Name("two-factor.recovery-codes");
                Route.Delete<TwoFactorController>("/settings/two-factor", c => c.Disable).Name("two-factor.disable");
            });
        });
    }
}
