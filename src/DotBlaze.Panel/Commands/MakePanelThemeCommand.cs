namespace DotBlaze.Panel.Commands;

public sealed class MakePanelThemeCommand : GeneratorCommand
{
    public override string Signature => "make:panel-theme {name} {--f|force}";
    public override string Description => "Create a panel theme stylesheet with light and dark surface tokens.";

    public override async Task<int> Handle()
    {
        var result = await GenerateFiles((_, name) => new Dictionary<string, string>
        {
            [$"wwwroot/css/panel/{name}.css"] = $$"""
                /* Register in your panel provider: .Theme("~/css/panel/{{name}}.css")
                   Optionally select a base first: .Theme(PanelTheme.Soft)
                   Use .Colors(...) for palettes and .Font(...) for the font stack. */
                :root {
                    --fi-body-bg: var(--gray-50);
                    --fi-surface: #ffffff;
                    --fi-surface-hover: var(--gray-50);
                    --fi-text: var(--gray-950);
                    --fi-text-muted: var(--gray-500);
                    --fi-divider: var(--gray-200);
                }

                :root.dark {
                    --fi-body-bg: var(--gray-950);
                    --fi-surface: var(--gray-900);
                    --fi-surface-hover: rgb(255 255 255 / 0.05);
                    --fi-text: #ffffff;
                    --fi-text-muted: var(--gray-400);
                    --fi-divider: rgb(255 255 255 / 0.1);
                }

                /* Add component overrides using the panel's .fi-* CSS hooks below. */
                """
        });
        if (result == 0) Info($"  Register in your panel provider: .Theme(\"~/css/panel/{Argument("name")}.css\")");
        return result;
    }
}
