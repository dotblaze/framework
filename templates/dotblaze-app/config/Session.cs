namespace DotBlazeApp.Configuration;

public class SessionConfig : ConfigFile
{
    public override object Values() => new { store = "", lifetime = 120, cookie = ".dotblaze.session" };
}
