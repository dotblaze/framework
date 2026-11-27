namespace DotBlazeApp.Configuration;

public class BroadcastingConfig : ConfigFile
{
    public override object Values() => new { driver = "local", connection = "default", path = "/broadcasting" };
}
