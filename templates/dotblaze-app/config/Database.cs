namespace DotBlazeApp.Configuration;

public class DatabaseConfig : ConfigFile
{
    public override object Values() => new
    {
        @default = Env("DB_CONNECTION", "sqlite"),
        connections = new
        {
            sqlite = new { driver = "sqlite", database = Env("DB_DATABASE", "database/app.db") },
            pgsql = new
            {
                driver = "pgsql",
                host = Env("DB_HOST", "127.0.0.1"),
                port = Env("DB_PORT", 5432),
                database = Env("DB_DATABASE", "dotblaze"),
                username = Env("DB_USERNAME", "postgres"),
                password = Env("DB_PASSWORD"),
            },
            mysql = new
            {
                driver = "mysql",
                host = Env("DB_HOST", "127.0.0.1"),
                port = Env("DB_PORT", 3306),
                database = Env("DB_DATABASE", "dotblaze"),
                username = Env("DB_USERNAME", "root"),
                password = Env("DB_PASSWORD"),
            },
            sqlsrv = new
            {
                driver = "sqlsrv",
                host = Env("DB_HOST", "127.0.0.1"),
                port = Env("DB_PORT", 1433),
                database = Env("DB_DATABASE", "dotblaze"),
                username = Env("DB_USERNAME", "sa"),
                password = Env("DB_PASSWORD"),
            },
            oracle = new
            {
                driver = "oracle",
                host = Env("DB_HOST", "127.0.0.1"),
                port = Env("DB_PORT", 1521),
                database = Env("DB_DATABASE", "FREEPDB1"),
                username = Env("DB_USERNAME", "dotblaze"),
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
