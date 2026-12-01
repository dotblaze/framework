# ExamplePackage

A discoverable DotBlaze package targeting .NET 10 and DotBlaze 1.1.x.

```shell
dotnet test ExamplePackage.slnx
dotnet pack src/ExamplePackage -c Release -o artifacts
```

The small host deliberately does not register the provider or reference a package type. The test starts that host using `DotBlaze.Testing` and checks automatic provider discovery. The NuGet consumer check below also exercises command discovery.

## Test the actual NuGet package

From this directory, create an application outside this solution so it cannot accidentally use project references:

```shell
dotnet new dotblaze-app -n PackageConsumer -o ../PackageConsumer
dotnet add ../PackageConsumer package ExamplePackage --version 1.0.0 --no-restore
dotnet restore ../PackageConsumer --source ./artifacts --source https://api.nuget.org/v3/index.json
dotnet run --project ../PackageConsumer -- ExamplePackage:hello Ada
```

Expected: `Hello, Ada.` No provider registration or reference to a package type is needed. Use a fresh prerelease version when repeating pack/install tests to avoid NuGet's immutable-version cache.

Before publishing, replace the example behavior and command name, describe the package, set `Authors` and `RepositoryUrl`, and choose your own `PackageLicenseExpression` or packaged license file. Do not copy an assumed framework license. Keep runtime dependencies aligned with the supported DotBlaze version and document upgrades. NuGet publication is a separate, explicit action.

See [Package Development](https://github.com/dotblaze/framework/blob/1.x/docs/packages.md) and [Package Compatibility](https://github.com/dotblaze/framework/blob/1.x/docs/package-compatibility.md).
