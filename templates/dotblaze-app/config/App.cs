namespace DotBlazeApp.Configuration;

public class AppConfig : ConfigFile
{
    public override object Values() => new
    {
        name = Env("APP_NAME", "DotBlazeApp"),
        env = EnvironmentName, // Resolved from APP_ENV before the host starts.
        url = Env("APP_URL"),
        key = Env("APP_KEY"),
        previous_keys = Env("APP_PREVIOUS_KEYS"), // Comma separated; still accepted after APP_KEY was replaced.
        locale = "en",
        fallback_locale = "en",
        timezone = "UTC",
    };
}
