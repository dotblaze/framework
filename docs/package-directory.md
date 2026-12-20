# Package Directory

A curated documentation directory, not another registry. Install packages through NuGet; a source entry does **not** prove a version has been published. All entries below are maintained by **DotBlaze contributors** in the [framework repository](https://github.com/dotblaze/framework), target **.NET 10 / DotBlaze 1.5.x in this source line**, and have status **maintained in-tree**. Keep first-party versions aligned; consult [compatibility guidance](package-compatibility.md), the actual NuGet release and its license before installation.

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
| DotBlaze.Settings | Typed settings with revisions | [Source](../src/DotBlaze.Settings), [settings](workspaces.md#settings) |
| DotBlaze.Tenancy | Tenant context and shared database model scope | [Source](../src/DotBlaze.Tenancy), [tenancy](workspaces.md#tenancy) |
| DotBlaze.Health | Liveness and readiness probes | [Source](../src/DotBlaze.Health), [health](workspaces.md#health) |
| DotBlaze.Panel.Teams | Membership, invitations and ownership | [Source](../src/DotBlaze.Panel.Teams), [teams](workspaces.md#teams) |
| DotBlaze.Panel.SavedFilters | Private table views | [Source](../src/DotBlaze.Panel.SavedFilters), [saved views](workspaces.md#views) |
| DotBlaze.Storage.S3 | S3-compatible storage | [Source](../src/DotBlaze.Storage.S3), [filesystem](filesystem.md) |
| DotBlaze.Panel | Resource-based admin framework and Live runtime | [Source](../src/DotBlaze.Panel), [Panel](panel.md) |
| DotBlaze.Permission | Scoped roles and permissions | [Source](../src/DotBlaze.Permission), [permissions](permissions-and-activity.md#permissions) |
| DotBlaze.ActivityLog | Transactional activity history | [Source](../src/DotBlaze.ActivityLog), [audit](permissions-and-activity.md#activity) |
| DotBlaze.Panel.Permission | Role management plugin | [Source](../src/DotBlaze.Panel.Permission), [plugins](permissions-and-activity.md#plugins) |
| DotBlaze.Panel.ActivityLog | Record timeline plugin | [Source](../src/DotBlaze.Panel.ActivityLog), [plugins](permissions-and-activity.md#plugins) |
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

<a name="local-previews"></a>

## Local previews

These experimental packages were packed together locally on .NET 10. Review the [deployment checks](operations.md#deployment) before upgrading.

| Package | Purpose | Source / documentation |
|---|---|---|
| DotBlaze.Money | Currency amounts, rounding and exchange | [Source](../src/DotBlaze.Money), [Business libraries](business.md#calculation-and-rendering) |
| DotBlaze.Invoice | Line taxes and transactional invoice numbering | [Source](../src/DotBlaze.Invoice), [Business libraries](business.md#calculation-and-rendering) |
| DotBlaze.Recurring | Calendar schedules and monthly posting | [Source](../src/DotBlaze.Recurring), [Business libraries](business.md#calculation-and-rendering) |
| DotBlaze.Geography | Distances and HTTPS geocoding | [Source](../src/DotBlaze.Geography), [Business libraries](business.md#calculation-and-rendering) |
| DotBlaze.Barcode | QR images and EAN-13 modules | [Source](../src/DotBlaze.Barcode), [Business libraries](business.md#calculation-and-rendering) |
| DotBlaze.Revision | Versioned JSON snapshots | [Source](../src/DotBlaze.Revision), [Business libraries](business.md#scoped-state) |
| DotBlaze.Comments | Discussions and validated mentions | [Source](../src/DotBlaze.Comments), [Business libraries](business.md#scoped-state) |
| DotBlaze.Notice | Announcements and acknowledgement receipts | [Source](../src/DotBlaze.Notice), [Business libraries](business.md#scoped-state) |
| DotBlaze.Scout | Search indexing | [Source](../src/DotBlaze.Scout), [Operations](operations.md#api-and-data-packages) |
| DotBlaze.OpenApi | Versioned API contracts | [Source](../src/DotBlaze.OpenApi), [Operations](operations.md#api-and-data-packages) |
| DotBlaze.MediaLibrary | Private attachments and thumbnails | [Source](../src/DotBlaze.MediaLibrary), [Operations](operations.md#api-and-data-packages) |
| DotBlaze.Excel | CSV and XLSX import and export | [Source](../src/DotBlaze.Excel), [Operations](operations.md#api-and-data-packages) |
| DotBlaze.Pdf | Text and HTML rendering | [Source](../src/DotBlaze.Pdf), [Operations](operations.md#api-and-data-packages) |
| DotBlaze.Workflow | Approval transitions | [Source](../src/DotBlaze.Workflow), [Operations](operations.md#api-and-data-packages) |
| DotBlaze.Document | Submission, publication and revision restore | [Source](../src/DotBlaze.Document), [Operations](operations.md#run-the-editorial-example) |
| DotBlaze.Report | Grouped exports and pivot totals | [Source](../src/DotBlaze.Report), [Operations](operations.md#reports-and-translations) |
| DotBlaze.Webhook | Delivery, retries and history | [Source](../src/DotBlaze.Webhook), [Operations](operations.md#business-operations) |
| DotBlaze.Cashier | Billing simulation and Stripe test mode | [Source](../src/DotBlaze.Cashier), [Operations](operations.md#business-operations) |
| DotBlaze.Pennant | Feature rollout | [Source](../src/DotBlaze.Pennant), [Operations](operations.md#business-operations) |
| DotBlaze.Backup | Snapshots and restore | [Source](../src/DotBlaze.Backup), [Operations](operations.md#business-operations) |
| DotBlaze.Impersonate | Read-only support sessions | [Source](../src/DotBlaze.Impersonate), [Operations](operations.md#business-operations) |
| DotBlaze.LocalizationManager | Translation overrides and fallback | [Source](../src/DotBlaze.LocalizationManager), [Operations](operations.md#reports-and-translations) |
| DotBlaze.Sitemap | Public page indexes | [Source](../src/DotBlaze.Sitemap), [Operations](operations.md#backend-integration) |
| DotBlaze.SEO | Page metadata and JSON-LD | [Source](../src/DotBlaze.SEO), [Operations](operations.md#backend-integration) |
| DotBlaze.Automation | Conditional actions and attempt history | [Source](../src/DotBlaze.Automation), [Operations](operations.md#team-requests) |
| DotBlaze.FormBuilder | Versioned forms and answers | [Source](../src/DotBlaze.FormBuilder), [Operations](operations.md#team-requests) |
| DotBlaze.DataGrid | Editable rows and conflict handling | [Source](../src/DotBlaze.DataGrid), [Operations](operations.md#team-requests) |
| DotBlaze.Passport | OAuth consent and OpenIddict integration | [Source](../src/DotBlaze.Passport), [Operations](operations.md#visual-tools-and-opt-in-integrations) |
| DotBlaze.AI.Panel | Permission-filtered summaries and sources | [Source](../src/DotBlaze.AI.Panel), [Operations](operations.md#visual-tools-and-opt-in-integrations) |
| DotBlaze.Panel.Operations | Document approvals, dashboards and scheduled reports | [Source](../src/DotBlaze.Panel.Operations), [Operations](operations.md#run-the-editorial-example) |

## Community packages

No community packages have been curated yet. Do not list examples or test fixtures as installable products. To propose an entry, submit a documentation change containing:

- NuGet ID and link, purpose, maintainer and repository;
- supported .NET/DotBlaze versions and the date/version last verified;
- license, maintenance status (`active`, `maintenance-only`, `unmaintained`, or `archived`), and any replacement;
- evidence of a tested packed-package installation path and upgrade instructions.

Listing is not a security audit, endorsement, support guarantee or transfer of maintenance to DotBlaze. Maintainers update compatibility/status when releases change; stale entries should be marked rather than silently implied to work. Accounts, ratings and installation services are deliberately outside this directory.
