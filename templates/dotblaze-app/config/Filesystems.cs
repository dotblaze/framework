namespace DotBlazeApp.Configuration;

public class FilesystemsConfig : ConfigFile
{
    public override object Values() => new
    {
        @default = "local",
        disks = new
        {
            local = new { driver = "local", root = "storage/app/private" },
            @public = new { driver = "local", root = "storage/app/public", url = "/storage" },
            s3 = new
            {
                driver = "s3",
                key = Env("AWS_ACCESS_KEY_ID"),
                secret = Env("AWS_SECRET_ACCESS_KEY"),
                region = "us-east-1",
                bucket = Env("AWS_BUCKET"),
                endpoint = Env("AWS_ENDPOINT"),
                use_path_style_endpoint = Env("AWS_USE_PATH_STYLE_ENDPOINT", false),
            },
        },
    };
}
