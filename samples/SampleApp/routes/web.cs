namespace SampleApp.Routes;

public static class Web
{
    // shortcut: memakai MapControllerRoute langsung, diganti facade Route di Fase 2.
    public static void Map(WebApplication app)
    {
        app.MapControllerRoute("home", "/", new { controller = "Home", action = "Index" });
    }
}
