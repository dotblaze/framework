using DotBlaze.Drivers;
using StackExchange.Redis;

namespace DotBlaze;

/// <summary>Laravel's Redis facade: raw commands on a connection from config/database.json, e.g. <c>await Redis.Connection().StringIncrementAsync("visits")</c>.</summary>
public static class Redis
{
    public static IDatabase Connection(string name = "default") => Facade.Resolve<RedisConnections>().Connection(name);
}
