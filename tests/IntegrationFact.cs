using System.Reflection;
using Xunit.Sdk;

namespace DotBlaze;

// Skip only when the service is absent. An unreachable configured service must fail.
internal sealed class IntegrationFactAttribute : FactAttribute
{
    public IntegrationFactAttribute(string variable)
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(variable)))
            Skip = $"Set {variable} to run this integration test.";
    }
}

internal sealed class RedisDataAttribute : DataAttribute
{
    public RedisDataAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("DOTBLAZE_TEST_REDIS")))
            Skip = "Set DOTBLAZE_TEST_REDIS to run the Redis case.";
    }

    public override IEnumerable<object[]> GetData(MethodInfo testMethod) => [["redis"]];
}
