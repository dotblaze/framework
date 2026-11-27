namespace DotBlazeApp.Configuration;

public class DatabaseConfig : ConfigFile
{
    public override object Values() => new
    {
        @default = "sqlite",
        connections = new
        {
            sqlite = new { driver = "sqlite", database = "database/app.db" },
            pgsql = new
            {
                driver = "pgsql",
                host = "127.0.0.1",
                port = "5432",
                database = "dotblaze",
                username = "postgres",
                password = Env("DB_PASSWORD"),
            },
            mysql = new
            {
                driver = "mysql",
                host = "127.0.0.1",
                port = "3306",
                database = "dotblaze",
                username = "root",
                password = Env("DB_PASSWORD"),
            },
            sqlsrv = new
            {
                driver = "sqlsrv",
                host = "127.0.0.1",
                port = "1433",
                database = "dotblaze",
                username = "sa",
                password = Env("DB_PASSWORD"),
            },
        },
        redis = new
        {
            @default = new { host = Env("REDIS_HOST"), port = 6379, password = Env("REDIS_PASSWORD"), database = 0 },
            cache = new { host = Env("REDIS_HOST"), port = 6379, password = Env("REDIS_PASSWORD"), database = 1 },
        },
    };
}
