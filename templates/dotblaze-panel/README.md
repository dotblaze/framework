# Panel provider template

An **item template for an existing DotBlaze application**, not a demo application.

After referencing `DotBlaze.Panel` and installing `DotBlaze.Templates`:

```sh
dotnet new dotblaze-panel -n YourAppNamespace -o app/Providers/Panel
```

The generated `AdminPanelProvider` denies access until you configure `.Access(...)`. It discovers resources in `YourAppNamespace.Panel.Resources`. Set `-n` to the application's root namespace. Configure the application's existing login first (`dotblaze make:auth` when needed). No models, migrations, sample accounts, seed data, or UI asset copies are generated. Do not generate a second provider for an already registered panel.

Alternatively, use `dotblaze make:panel Admin` from the installed package. Generate resource/schema/table/page classes with `dotblaze make:panel-resource Product --generate --view` after creating and building the model.

The separate working example is `samples/SampleApp/app/Panel/Resources/Posts`. See `docs/panel.md` for usage and current feature coverage.
