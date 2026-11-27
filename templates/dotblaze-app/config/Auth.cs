namespace DotBlazeApp.Configuration;

public class AuthConfig : ConfigFile
{
    public override object Values() => new
    {
        home = "/",
        login = "/login",
        lifetime = 120,
        remember_days = 400,
        passwords = new { expire = 60, throttle = 60 },
        verification = new { expire = 60 },
    };
}
