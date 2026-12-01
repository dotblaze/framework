# Panel provider template

An **item template for an existing DotBlaze application**, not a demo application.

After referencing `DotBlaze.Panel` and installing `DotBlaze.Templates`:

```sh
dotnet new dotblaze-panel -n YourAppNamespace -o app/Providers
```

The generated provider denies panel access until you configure `CanAccess` and register resources. Set `-n` to the application's root namespace. Configure the application's existing login first (`dotblaze make:auth` when needed). No models, migrations, sample accounts, seed data, or UI asset copies are generated. Do not generate a second provider if your app already calls `AddPanel`.

The separate working example is `samples/SampleApp/app/Panel/PostResource.cs`. See `docs/panel.md` for the resource contract and MVP limits.
