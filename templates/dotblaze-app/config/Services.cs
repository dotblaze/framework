namespace DotBlazeApp.Configuration;

public class ServicesConfig : ConfigFile
{
    public override object Values() => new
    {
        github = new
        {
            client_id = Env("GITHUB_CLIENT_ID"),
            client_secret = Env("GITHUB_CLIENT_SECRET"),
            redirect = "/auth/github/callback",
        },
        google = new
        {
            client_id = Env("GOOGLE_CLIENT_ID"),
            client_secret = Env("GOOGLE_CLIENT_SECRET"),
            redirect = "/auth/google/callback",
        },
        microsoft = new
        {
            client_id = Env("MICROSOFT_CLIENT_ID"),
            client_secret = Env("MICROSOFT_CLIENT_SECRET"),
            redirect = "/auth/microsoft/callback",
            tenant = Env("MICROSOFT_TENANT", "common"),
        },
    };
}
