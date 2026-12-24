# Package Directory

A curated documentation directory, not another registry. Install packages through NuGet; a source entry does **not** prove a version has been published. All entries below are maintained by **DotBlaze contributors** in the [framework repository](https://github.com/dotblaze/framework), target **.NET 10 / DotBlaze 1.5.x in this source line**, and have status **stable, maintained in-tree**. Keep first-party versions aligned; consult [compatibility guidance](package-compatibility.md), the actual NuGet release and its license before installation.

| Package | Purpose | Source / documentation |
|---|---|---|
| DotBlaze | Core web framework | [Source](../src/DotBlaze), [installation](installation.md) |
| DotBlaze.Cli | Application CLI and generators | [Source](../src/DotBlaze.Cli), [DotBlaze CLI](cli.md) |
| DotBlaze.Templates | Application and tested package templates | [Source](../templates), [Application, package and Panel templates](templates.md) |
| DotBlaze.Testing | Small-host HTTP, database and live testing | [Source](../src/DotBlaze.Testing), [testing](testing.md) |
| DotBlaze.Dusk | Browser tests in Chromium | [Source](../src/DotBlaze.Dusk), [Dusk](dusk.md) |
| DotBlaze.Boost | MCP server, guidelines and skills for coding agents | [Source](../src/DotBlaze.Boost), [Boost](boost.md) |
| DotBlaze.Database.MySql | MySQL driver | [Source](../src/DotBlaze.Database.MySql), [MySQL driver](database-mysql.md) |
| DotBlaze.Database.Oracle | Oracle Database 19c+ driver | [Source](../src/DotBlaze.Database.Oracle), [Oracle Database driver](database-oracle.md) |
| DotBlaze.Database.Postgres | PostgreSQL driver | [Source](../src/DotBlaze.Database.Postgres), [PostgreSQL driver](database-postgres.md) |
| DotBlaze.Database.SqlServer | SQL Server driver | [Source](../src/DotBlaze.Database.SqlServer), [SQL Server driver](database-sql-server.md) |
| DotBlaze.Redis | Redis-backed framework services | [Source](../src/DotBlaze.Redis), [Redis](redis.md) |
| DotBlaze.Settings | Typed settings with revisions | [Source](../src/DotBlaze.Settings), [Typed settings and revisions](settings.md) |
| DotBlaze.Tenancy | Tenant context and shared database model scope | [Source](../src/DotBlaze.Tenancy), [Tenant context and isolation](tenancy.md) |
| DotBlaze.Health | Liveness and readiness probes | [Source](../src/DotBlaze.Health), [Liveness and readiness checks](health.md) |
| DotBlaze.Panel.Teams | Membership, invitations and ownership | [Source](../src/DotBlaze.Panel.Teams), [Teams and invitations](panel-teams.md) |
| DotBlaze.Panel.SavedFilters | Private table views | [Source](../src/DotBlaze.Panel.SavedFilters), [Private table views](panel-saved-filters.md) |
| DotBlaze.Storage.S3 | S3-compatible storage | [Source](../src/DotBlaze.Storage.S3), [S3 object storage](storage-s3.md) |
| DotBlaze.Storage.Azure | Azure Blob Storage disk | [Source](../src/DotBlaze.Storage.Azure), [Azure Blob Storage](filesystem.md#azure-blob-storage) |
| DotBlaze.Storage.Sftp | SFTP disk | [Source](../src/DotBlaze.Storage.Sftp), [SFTP](filesystem.md#sftp) |
| DotBlaze.Aws | SQS queue driver and SES mail transport | [Source](../src/DotBlaze.Aws), [SQS](queues.md#sqs-driver), [SES](mail.md#api-transports) |
| DotBlaze.Panel | Resource-based admin framework and Live runtime | [Source](../src/DotBlaze.Panel), [Panel](panel.md) |
| DotBlaze.Permission | Scoped roles and permissions | [Source](../src/DotBlaze.Permission), [Scoped roles and permissions](permission.md) |
| DotBlaze.ActivityLog | Transactional activity history | [Source](../src/DotBlaze.ActivityLog), [Transactional activity history](activity-log.md) |
| DotBlaze.Panel.Permission | Role management plugin | [Source](../src/DotBlaze.Panel.Permission), [Role management in Panel](panel-permission.md) |
| DotBlaze.Panel.ActivityLog | Record timeline plugin | [Source](../src/DotBlaze.Panel.ActivityLog), [Record activity timelines](panel-activity-log.md) |
| DotBlaze.Schemas | Component trees and section layouts | [Source](../src/DotBlaze.Schemas), [Panel](panel.md) |
| DotBlaze.Forms | Declarative scalar fields and validation | [Source](../src/DotBlaze.Forms), [Panel](panel.md) |
| DotBlaze.Tables | Columns, query filters, search and pagination | [Source](../src/DotBlaze.Tables), [Panel](panel.md) |
| DotBlaze.Actions | Record and bulk action definitions | [Source](../src/DotBlaze.Actions), [Panel](panel.md) |
| DotBlaze.Infolists | Read-only entry definitions | [Source](../src/DotBlaze.Infolists), [Panel](panel.md) |
| DotBlaze.Widgets | Stats overview widgets | [Source](../src/DotBlaze.Widgets), [Panel](panel.md) |
| DotBlaze.Notifications | Panel flash feedback | [Source](../src/DotBlaze.Notifications), [Panel](panel.md) |
| DotBlaze.Support | Declared property paths and scalar conversion | [Source](../src/DotBlaze.Support), [Property paths and scalar values](support.md) |
| DotBlaze.UI | Blade UI components | [Source](../src/DotBlaze.UI), [UI](ui.md) |
| DotBlaze.Icon | Inline SVG icon sets | [Source](../src/DotBlaze.Icon), [icons](icons.md) |
| DotBlaze.Image | Raster image processing | [Source](../src/DotBlaze.Image), [images](images.md) |
| DotBlaze.AI | AI provider integration | [Source](../src/DotBlaze.AI), [AI SDK](ai-sdk.md) |
| DotBlaze.Mcp | MCP integration | [Source](../src/DotBlaze.Mcp), [MCP](mcp.md) |
| DotBlaze.Horizon | Queue dashboard | [Source](../src/DotBlaze.Horizon), [Horizon](horizon.md) |
| DotBlaze.Telescope | Debugging dashboard | [Source](../src/DotBlaze.Telescope), [Telescope](telescope.md) |
| DotBlaze.Pulse | Performance dashboard | [Source](../src/DotBlaze.Pulse), [Pulse](pulse.md) |
| DotBlaze.Tinker | Interactive application console | [Source](../src/DotBlaze.Tinker), [Interactive C# with Tinker](tinker.md) |

<a name="application-packages"></a>

## Application packages

Review the [per-package checks and NuGet installation test](package-readiness.md) and [deployment checks](operations.md#deployment) before upgrading.

| Package | Purpose | Source / documentation |
|---|---|---|
| DotBlaze.Money | Currency amounts, rounding and exchange | [Source](../src/DotBlaze.Money), [Money and currency conversion](money.md) |
| DotBlaze.Invoice | Line taxes and transactional invoice numbering | [Source](../src/DotBlaze.Invoice), [Invoice totals and numbering](invoice.md) |
| DotBlaze.Recurring | Calendar schedules and monthly posting | [Source](../src/DotBlaze.Recurring), [Recurring schedules](recurring.md) |
| DotBlaze.Geography | Distances and HTTPS geocoding | [Source](../src/DotBlaze.Geography), [Distances and geocoding](geography.md) |
| DotBlaze.Barcode | QR images and EAN-13 modules | [Source](../src/DotBlaze.Barcode), [QR codes and EAN-13](barcode.md) |
| DotBlaze.Revision | Versioned JSON snapshots | [Source](../src/DotBlaze.Revision), [Versioned snapshots](revision.md) |
| DotBlaze.Comments | Discussions and validated mentions | [Source](../src/DotBlaze.Comments), [Discussions and mentions](comments.md) |
| DotBlaze.Notice | Announcements and acknowledgement receipts | [Source](../src/DotBlaze.Notice), [Announcements and receipts](notice.md) |
| DotBlaze.Scout | Tenant-scoped search with seven drivers | [Source](../src/DotBlaze.Scout), [Scout](scout.md) |
| DotBlaze.OpenApi | Versioned API contracts | [Source](../src/DotBlaze.OpenApi), [OpenAPI contracts](openapi.md) |
| DotBlaze.MediaLibrary | Private attachments and thumbnails | [Source](../src/DotBlaze.MediaLibrary), [Private media and thumbnails](media-library.md) |
| DotBlaze.Excel | CSV and XLSX import and export | [Source](../src/DotBlaze.Excel), [CSV and XLSX exchange](excel.md) |
| DotBlaze.Pdf | Text and HTML rendering | [Source](../src/DotBlaze.Pdf), [Text and HTML to PDF](pdf.md) |
| DotBlaze.Workflow | Approval transitions | [Source](../src/DotBlaze.Workflow), [Approval workflows](workflow.md) |
| DotBlaze.Document | Submission, publication and revision restore | [Source](../src/DotBlaze.Document), [Document revisions and approval](document.md) |
| DotBlaze.Report | Grouped exports and pivot totals | [Source](../src/DotBlaze.Report), [Grouped reports and exports](report.md) |
| DotBlaze.Webhook | Delivery, retries and history | [Source](../src/DotBlaze.Webhook), [Webhook outbox and retries](webhooks.md) |
| DotBlaze.Cashier | Billing simulation, Stripe test mode and opt-in live billing | [Source](../src/DotBlaze.Cashier), [Subscription billing and reconciliation](cashier.md) |
| DotBlaze.Pennant | Feature rollout | [Source](../src/DotBlaze.Pennant), [Feature flags and gradual rollout](pennant.md) |
| DotBlaze.Backup | Snapshots and restore | [Source](../src/DotBlaze.Backup), [Snapshots and restore checks](backup.md) |
| DotBlaze.Passkeys | Login with a fingerprint, face or security key | [Source](../src/DotBlaze.Passkeys), [Passkeys](passkeys.md) |
| DotBlaze.Impersonate | Read-only support sessions | [Source](../src/DotBlaze.Impersonate), [Read-only support sessions](impersonation.md) |
| DotBlaze.LocalizationManager | Translation overrides and fallback | [Source](../src/DotBlaze.LocalizationManager), [Translation overrides](localization-manager.md) |
| DotBlaze.Sitemap | Public page indexes | [Source](../src/DotBlaze.Sitemap), [Publishing a sitemap](sitemap.md) |
| DotBlaze.SEO | Page metadata and JSON-LD | [Source](../src/DotBlaze.SEO), [Page metadata and structured data](seo.md) |
| DotBlaze.Automation | Conditional actions and attempt history | [Source](../src/DotBlaze.Automation), [Event triggers and retryable actions](automation.md) |
| DotBlaze.FormBuilder | Versioned forms and answers | [Source](../src/DotBlaze.FormBuilder), [Versioned forms and answers](form-builder.md) |
| DotBlaze.DataGrid | Editable rows and conflict handling | [Source](../src/DotBlaze.DataGrid), [Editable data grids](data-grid.md) |
| DotBlaze.Passport | OAuth consent and OpenIddict integration | [Source](../src/DotBlaze.Passport), [OAuth authorization and consent](passport.md) |
| DotBlaze.AI.Panel | Permission-filtered summaries and sources | [Source](../src/DotBlaze.AI.Panel), [Permission-aware AI summaries](ai-panel.md) |
| DotBlaze.Panel.Operations | Document approvals, dashboards and scheduled reports | [Source](../src/DotBlaze.Panel.Operations), [Operations dashboard and report jobs](panel-operations.md) |

## Community packages

No community packages have been curated yet. Do not list examples or test fixtures as installable products. To propose an entry, submit a documentation change containing:

- NuGet ID and link, purpose, maintainer and repository;
- supported .NET/DotBlaze versions and the date/version last verified;
- license, maintenance status (`active`, `maintenance-only`, `unmaintained`, or `archived`), and any replacement;
- evidence of a tested packed-package installation path and upgrade instructions.

Listing is not a security audit, endorsement, support guarantee or transfer of maintenance to DotBlaze. Maintainers update compatibility/status when releases change; stale entries should be marked rather than silently implied to work. Accounts, ratings and installation services are deliberately outside this directory.
