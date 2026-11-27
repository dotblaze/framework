namespace SampleApp.Configuration;

public class AppConfig : ConfigFile
{
    public override object Values() => new
    {
        name = "SampleApp",
        url = Env("APP_URL"),
        key = Env("APP_KEY"),
        locale = "en",
        fallback_locale = "en",
        timezone = "UTC",
    };
}
