# Package Compatibility

This is the package-author contract for this source line, not a claim that an unreleased artifact exists on NuGet. See the [package directory](package-directory.md), [package development guide](packages.md) and [release checks](contributions.md#releasing).

## Supported versions

This checkout targets **.NET 10 (`net10.0`) and DotBlaze 1.5.x**. First-party runtime packages are built and released together: use the same exact version for DotBlaze, its drivers, UI and testing packages. The CLI and templates should come from that release too. Do not infer compatibility with another release from a successful NuGet restore alone.

Community packages declare their supported target frameworks and DotBlaze range in their NuGet dependencies and README. Start with the version actually tested. Widen the supported range only after testing both its oldest supported version and the latest supported release, including installation of the packed package into a fresh official application. Prereleases are opt-in; no forward compatibility with later prereleases is promised.

## Public versus internal

The supported package extension points are the **public APIs documented in the matching version's documentation**: `[DotBlazePackage]`, `Provider.Register`/`Boot`, `MergeConfig`, `Publishes`, commands and generators, models/migrations, routing, views, and `DotBlaze.Testing`. Public signatures used by these documented APIs are part of that surface.

An accessible implementation type is not automatically a supported extension point. Internal types, reflection into implementation details, build intermediate files, generated Razor output, and friend-assembly access (`InternalsVisibleTo`) are not contracts for third-party packages. First-party packages can use internals because they ship together. For example, the internal command dispatcher is not a testing API: exercise a package command through the consuming application's `dotnet run -- ...` entry point.

The editor source layout documented in [Package Development](packages.md#editor-package-integration) is a separate static tooling contract; it does not register runtime views or execute providers.

## Breaking changes and deprecations

For stable releases, patch releases fix defects and security issues; minor releases add compatible functionality. Removal or incompatible changes to documented public APIs require a major release. Security fixes may intentionally reject previously accepted unsafe behavior; release notes must explain that change and its impact.

Before removing a supported API, mark it obsolete with its replacement, document the migration, and retain it through the current major line where safe. Do not silently change package discovery, published resource destinations, command names or persisted data formats. Changes to undocumented internals can occur without a third-party compatibility promise. Preview APIs explicitly marked experimental do not carry the stable contract.

Each breaking release must include an upgrade guide with affected versions/APIs, before-and-after examples, config/command/resource changes, data migration steps and rollback limitations. There is no historical upgrade guide implied by this policy; use the release notes for the version you actually install.

## Upgrade checklist

1. Read the target release notes and the package's supported-version declaration. Commit or back up your application and published overrides; back up data before migrations.
2. Update first-party package references together. Restore, build and run package tests against the target version.
3. Pack a fresh package version and install it into an application generated from the target official template. Verify provider startup, commands, requests and any shipped migrations/resources.
4. Review published resources before replacing them. `vendor:publish` preserves existing files; `--force` overwrites them and is not a multi-file transaction.
5. Restore and reload editor context after dependency changes. Compare custom component overrides with the new package sources.
6. Roll back package/config changes together if needed. Reverting a NuGet reference does not undo database migrations or restore overwritten files.

## Naming and licensing

- `DotBlaze` and the `DotBlaze.*` prefix identify first-party packages maintained with this framework. Community packages should use a maintainer-owned prefix, such as `Acme.Courier`, and state that they are independently maintained. This naming convention is not a claim of NuGet prefix reservation.
- NuGet package ID, assembly name and component namespace are separate. Discovery uses the assembly attribute; `vendor:publish --package` filters by assembly name. Choose unique command/component namespaces to avoid application/package collisions.
- Package authors choose and explicitly ship their own license using `PackageLicenseExpression` or `PackageLicenseFile`, with required notices for bundled assets. Templates intentionally do not choose a legal license for their author.
- **This framework checkout has no root license file and its NuGet metadata still has an unresolved license TODO. No open-source license grant is asserted here.** Check the actual release's terms or obtain permission before redistribution. The editor repository's license does not license the framework. Resolving that legal choice belongs to the copyright holder, not the template generator.
