namespace DotBlazeApp.Configuration;

public class SessionConfig : ConfigFile
{
    public override object Values() => new
    {
        driver = "memory", // memory, redis, database, cookie
        connection = "", // Empty: default database / Redis connection.
        table = "sessions",
        lifetime = 120,
        cookie = ".dotblaze.session",
    };
}
