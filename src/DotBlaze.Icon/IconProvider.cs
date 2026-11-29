using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

[assembly: DotBlaze.DotBlazePackage]

namespace DotBlaze.Icon;

/// <summary>Registers bundled SVG components when the package is installed.</summary>
public sealed class IconProvider : Provider
{
    public override void Register(IServiceCollection services, IConfiguration config) =>
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IComponentRenderer, IconRenderer>());
}
