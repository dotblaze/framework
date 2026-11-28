using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

[assembly: DotBlaze.DotBlazePackage]

namespace DotBlaze.ArtificialIntelligence;

public sealed class AiServiceProvider : Provider
{
    public override void Register(IServiceCollection services, IConfiguration config)
    {
        Publishes(services, new Dictionary<string, string> { ["publish/Ai.cs.stub"] = "config/Ai.cs" }, "config", "ai-config");
        services.AddHttpClient("DotBlaze.AI", client => client.Timeout = TimeSpan.FromMinutes(2));
        services.TryAddScoped<IAi, AiManager>();
        services.TryAddScoped<IConversationStore, DatabaseConversationStore>();
    }
}
