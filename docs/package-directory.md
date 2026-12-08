# Package Directory

A curated documentation directory, not another registry. Install packages through NuGet; a source entry does **not** prove a version has been published. All entries below are maintained by **DotBlaze contributors** in the [framework repository](https://github.com/dotblaze/framework), target **.NET 10 / DotBlaze 1.1.x in this source line**, and have status **maintained in-tree**. Keep first-party versions aligned; consult [compatibility guidance](package-compatibility.md), the actual NuGet release and its license before installation.

| Package | Purpose | Source / documentation |
|---|---|---|
| DotBlaze | Core web framework | [Source](../src/DotBlaze), [installation](installation.md) |
| DotBlaze.Cli | Application CLI and generators | [Source](../src/DotBlaze.Cli), [console](console.md) |
| DotBlaze.Templates | Application and tested package templates | [Source](../templates), [package development](packages.md) |
| DotBlaze.Testing | Small-host HTTP, database and live testing | [Source](../src/DotBlaze.Testing), [testing](testing.md) |
| DotBlaze.Database.MySql | MySQL driver | [Source](../src/DotBlaze.Database.MySql), [database](database.md) |
| DotBlaze.Database.Oracle | Oracle Database 19c+ driver | [Source](../src/DotBlaze.Database.Oracle), [database](database.md#oracle) |
| DotBlaze.Database.Postgres | PostgreSQL driver | [Source](../src/DotBlaze.Database.Postgres), [database](database.md) |
| DotBlaze.Database.SqlServer | SQL Server driver | [Source](../src/DotBlaze.Database.SqlServer), [database](database.md) |
| DotBlaze.Redis | Redis-backed framework services | [Source](../src/DotBlaze.Redis), [Redis](redis.md) |
| DotBlaze.Storage.S3 | S3-compatible storage | [Source](../src/DotBlaze.Storage.S3), [filesystem](filesystem.md) |
| DotBlaze.Panel | Resource-based admin framework and Live runtime | [Source](../src/DotBlaze.Panel), [Panel](panel.md) |
| DotBlaze.Schemas | Component trees and section layouts | [Source](../src/DotBlaze.Schemas), [Panel](panel.md) |
| DotBlaze.Forms | Declarative scalar fields and validation | [Source](../src/DotBlaze.Forms), [Panel](panel.md) |
| DotBlaze.Tables | Columns, query filters, search and pagination | [Source](../src/DotBlaze.Tables), [Panel](panel.md) |
| DotBlaze.Actions | Record and bulk action definitions | [Source](../src/DotBlaze.Actions), [Panel](panel.md) |
| DotBlaze.Infolists | Read-only entry definitions | [Source](../src/DotBlaze.Infolists), [Panel](panel.md) |
| DotBlaze.Widgets | Stats overview widgets | [Source](../src/DotBlaze.Widgets), [Panel](panel.md) |
| DotBlaze.Notifications | Panel flash feedback | [Source](../src/DotBlaze.Notifications), [Panel](panel.md) |
| DotBlaze.Support | Declared property paths and scalar conversion | [Source](../src/DotBlaze.Support), [Panel](panel.md) |
| DotBlaze.UI | Blade UI components | [Source](../src/DotBlaze.UI), [UI](ui.md) |
| DotBlaze.Icon | Inline SVG icon sets | [Source](../src/DotBlaze.Icon), [icons](icons.md) |
| DotBlaze.Image | Raster image processing | [Source](../src/DotBlaze.Image), [images](images.md) |
| DotBlaze.AI | AI provider integration | [Source](../src/DotBlaze.AI), [AI SDK](ai-sdk.md) |
| DotBlaze.Mcp | MCP integration | [Source](../src/DotBlaze.Mcp), [MCP](mcp.md) |
| DotBlaze.Horizon | Queue dashboard | [Source](../src/DotBlaze.Horizon), [Horizon](horizon.md) |
| DotBlaze.Telescope | Debugging dashboard | [Source](../src/DotBlaze.Telescope), [Telescope](telescope.md) |
| DotBlaze.Pulse | Performance dashboard | [Source](../src/DotBlaze.Pulse), [Pulse](pulse.md) |
| DotBlaze.Tinker | Interactive application console | [Source](../src/DotBlaze.Tinker), [console](console.md) |

## Community packages

No community packages have been curated yet. Do not list examples or test fixtures as installable products. To propose an entry, submit a documentation change containing:

- NuGet ID and link, purpose, maintainer and repository;
- supported .NET/DotBlaze versions and the date/version last verified;
- license, maintenance status (`active`, `maintenance-only`, `unmaintained`, or `archived`), and any replacement;
- evidence of a tested packed-package installation path and upgrade instructions.

Listing is not a security audit, endorsement, support guarantee or transfer of maintenance to DotBlaze. Maintainers update compatibility/status when releases change; stale entries should be marked rather than silently implied to work. Accounts, ratings and installation services are deliberately outside this directory.
