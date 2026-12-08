namespace DotBlaze.Panel.Commands;

public sealed class MakePanelCommand : GeneratorCommand
{
    public override string Signature => "make:panel {name} {--f|force}";
    public override string Description => "Create a panel provider with explicit access rules and resource discovery.";
    public override Task<int> Handle() => GenerateFiles((root, name) => new Dictionary<string, string>
    {
        [$"app/Providers/Panel/{name}PanelProvider.cs"] = $$"""
            using DotBlaze.Panel;
            using Panel = DotBlaze.Panel.Panel;

            namespace {{root}}.Providers.Panel;

            public sealed class {{name}}PanelProvider : PanelProvider
            {
                public override global::DotBlaze.Panel.Panel Panel(global::DotBlaze.Panel.Panel panel) => panel
                    .Id("{{name.ToLowerInvariant()}}")
                    .Path("{{name.ToLowerInvariant()}}")
                    .Login()
                    .BrandName("{{name}}")
                    .Access(_ => Task.FromResult(false))
                    .DiscoverResources(typeof({{name}}PanelProvider).Assembly, "{{root}}.Panel.Resources");
            }
            """
    });
}
