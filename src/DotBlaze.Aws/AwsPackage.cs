using Amazon;
using Amazon.Runtime;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace DotBlaze.Drivers;

/// <summary>Loaded by DotBlaze when a queue connection uses the sqs driver or a mailer the ses transport.</summary>
public sealed class AwsPackage : IDotBlazePackage
{
    public void Register(IServiceCollection services, IConfiguration config)
    {
        services.AddKeyedSingleton<IQueueConnector, SqsQueueConnector>("sqs");
        services.AddMailTransportFactory<SesTransportFactory>("ses");
    }
}

internal static class Aws
{
    /// <summary>The key and secret from config, or (without them) what the AWS SDK finds: environment, profile, or the server's role.</summary>
    public static AWSCredentials? Credentials(Func<string, string?> setting) => (setting("key"), setting("secret"), setting("token")) switch
    {
        ({ Length: > 0 } key, { Length: > 0 } secret, { Length: > 0 } token) => new SessionAWSCredentials(key, secret, token),
        ({ Length: > 0 } key, { Length: > 0 } secret, _) => new BasicAWSCredentials(key, secret),
        ({ Length: > 0 }, _, _) or (_, { Length: > 0 }, _) => throw new InvalidOperationException("AWS needs both \"key\" and \"secret\", or neither to use the server's own credentials."),
        _ => null,
    };

    public static T Configure<T>(T client, Func<string, string?> setting) where T : ClientConfig
    {
        var region = setting("region") is { Length: > 0 } r ? r : "us-east-1";
        if (setting("endpoint") is { Length: > 0 } endpoint) (client.ServiceURL, client.AuthenticationRegion) = (endpoint, region);
        else client.RegionEndpoint = RegionEndpoint.GetBySystemName(region);
        return client;
    }
}
