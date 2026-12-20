![DotBlaze banner](art/banner.svg)

# DotBlaze

A Laravel-style full-stack framework on ASP.NET Core (.NET 10): conventional folders, facades with fakes,
Eloquent-style models on EF Core, hand-written migrations, queues, mail and notifications, a `dotblaze` CLI
like Artisan, and Livewire-style live components. Views are Blade templates (`.blade.html`, with C#
expressions) or Razor, with Tailwind CSS and Alpine.js.

```csharp
public class PostController : BaseController
{
    public async Task<IActionResult> Update(Post post, PostRequest request)
    {
        await Authorize("update", post);
        await post.Update(new { request.Title, request.Body });
        return RedirectRoute("posts.show", new { post = post.Id }).With("status", "Post updated.");
    }
}
```

## Getting started

The packages are on [nuget.org](https://www.nuget.org/packages/DotBlaze). Install the template and the
`dotblaze` tool, then create an application (see [docs/installation.md](docs/installation.md)):

```shell
dotnet new install DotBlaze.Templates
dotnet tool install --global DotBlaze.Cli

dotblaze new Blog
cd Blog
dotblaze make:auth
dotblaze migrate
dotblaze serve
```

## AI coding skill

Use the [DotBlaze agent skill](skills/README.md) to give your coding assistant framework-specific
conventions for CRUD, Live components, Panel, and testing. Copy `skills/dotblaze` into your agent's
skills directory; see the installation and usage instructions in [skills/README.md](skills/README.md).

## Repository

| Path | Contents |
|---|---|
| `src/DotBlaze` | The framework (one package; modules per folder). |
| `src/DotBlaze.Database.*`, `src/DotBlaze.Storage.S3`, `src/DotBlaze.Redis` | Driver packages, loaded when the configuration uses them. |
| `src/DotBlaze.Cli` | The `dotblaze` tool. |
| `src/DotBlaze.Testing`, `src/DotBlaze.Tinker` | Test helpers, and the `dotblaze tinker` console (optional packages). |
| `src/DotBlaze.Panel` | [Resource-based admin framework](docs/panel.md): panel providers, Live forms/tables, pages, actions, policies and generators; separate Schemas, Forms, Tables, Actions, Infolists, Widgets, Notifications and Support packages. |
| `src/DotBlaze.Permission`, `src/DotBlaze.ActivityLog` | [Scoped roles and transactional history](docs/permissions-and-activity.md), with optional `DotBlaze.Panel.Permission` and `DotBlaze.Panel.ActivityLog` plugins. |
| `src/DotBlaze.Panel.Operations`, `samples/Visits` | [Document approvals, reports, optional clients and experimental packages](docs/operations.md). |
| `src/DotBlaze.Settings`, `src/DotBlaze.Tenancy`, `src/DotBlaze.Health` | [Settings, tenant isolation and health checks](docs/workspaces.md), with optional `DotBlaze.Panel.Teams` and `DotBlaze.Panel.SavedFilters` plugins. |
| `src/DotBlaze.Image` | Raster image processing with Magick.NET (optional package). |
| `src/DotBlaze.Icon` | [Inline SVG icons](docs/icons.md): Heroicons, Lucide, and Feather (optional package). |
| `src/DotBlaze.AI` | [AI agents, tools, streaming, media generation, and retrieval](docs/ai-sdk.md) (optional package). |
| `src/DotBlaze.Mcp` | [MCP servers, clients, tools, resources, prompts, Apps and Skills](docs/mcp.md) (optional package; Laravel parity in progress). |
| `src/DotBlaze.Horizon`, `src/DotBlaze.Telescope`, `src/DotBlaze.Pulse` | Dashboards for queues, debugging, and performance (optional packages). |
| `templates/dotblaze-app`, `templates/dotblaze-package` | Application and tested package templates (`dotnet new dotblaze-app` / `dotnet new dotblaze-package`), packed by `templates/DotBlaze.Templates.csproj`. |
| `samples/SampleApp` | A blog that exercises every module; its tests are the framework's end-to-end tests. |
| `tests/` | `DotBlaze.Tests` (with `DotBlaze.TestPackage`), `SampleApp.Tests`, `DotBlaze.Cli.Tests`, and the Playwright browser test in `tests/Browser`. |
| `docs/` | The documentation, one page per topic ([table of contents](docs/documentation.md), and a [comparison with Laravel](docs/compare-with-laravel.md)). |

## Developing the Live JavaScript runtime

Applications use the bundled runtime through `Live.Scripts()`. When editing the framework's JavaScript, start the watcher from the repository root:

```shell
cd src/DotBlaze/Live
npm ci
npm run dev
```

Run `npm ci` on first setup and after the lockfile changes. The watcher rebuilds the four bundles in `Assets/` as you edit `js/`. Use `npm run build` for a one-time build. Rebuild and restart the .NET application to serve the updated embedded assets. See [Live Components](docs/live.md#installation) for bundle options.

## Developing UI and Panel assets

From `src/DotBlaze.UI`, run `npm ci` followed by `npm run dev` to watch both packages, or `npm run build` for a one-time build. Edit UI modules in `js/components/` and `js/widgets/` and Panel modules in `src/DotBlaze.Panel/assets/js/`. Panel includes UI in its own bundle. Rebuild the .NET application to pick up updated embedded assets.

## License and release

DotBlaze 1.5.0 is licensed under the [MIT License](https://github.com/dotblaze/framework/blob/1.x/LICENSE).
Use matching versions of the framework, drivers, CLI and templates. See the [operations guide](docs/operations.md) for optional packages and test-mode integrations.

## Tests

```shell
dotnet test tests/DotBlaze.Tests
dotnet test tests/SampleApp.Tests
dotnet test tests/DotBlaze.Cli.Tests
```

They run on SQLite by default. CI also runs them on PostgreSQL, MySQL, and SQL Server, with moto (S3),
Mailpit (SMTP), Redis (`DOTBLAZE_TEST_REDIS`), and Chromium for the live components. See
[.github/workflows/ci.yml](.github/workflows/ci.yml) and [docs/contributions.md](docs/contributions.md).
