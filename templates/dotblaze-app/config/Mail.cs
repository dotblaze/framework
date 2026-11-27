namespace DotBlazeApp.Configuration;

public class MailConfig : ConfigFile
{
    public override object Values() => new
    {
        @default = "log",
        mailers = new
        {
            smtp = new
            {
                transport = "smtp",
                host = Env("MAIL_HOST"),
                port = 1025,
                username = Env("MAIL_USERNAME"),
                password = Env("MAIL_PASSWORD"),
                encryption = "",
            },
            log = new { transport = "log" },
            array = new { transport = "array" },
        },
        from = new { address = "hello@example.com", name = "DotBlazeApp" },
    };
}
