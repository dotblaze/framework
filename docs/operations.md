# Document approvals, reports and optional clients

- [Run the editorial example](#run-the-editorial-example)
- [Team requests](#team-requests)
  - [Reports and translations](#reports-and-translations)
  - [Local report measurements](#local-report-measurements)
- [Extending the operations dashboard](#extending-the-operations-dashboard)
- [API and data packages](#api-and-data-packages)
- [Business operations](#business-operations)
- [Visual tools and opt-in integrations](#visual-tools-and-opt-in-integrations)
- [Vue and React starters](#spa-starters)
- [Backend integration](#backend-integration)
- [Deployment](#deployment)

These are local previews. Use matching builds of DotBlaze, Actions, Excel and Panel. See the [deployment checks](#deployment) before upgrading.

<a name="run-the-editorial-example"></a>

## Run the editorial example

1. Build [SampleApp](../samples/SampleApp) and [create an editorial team](permissions-and-activity.md#editorial) on a disposable SQLite database. Run `dotnet run -- migrate` before opening the application. A team created with the older demo needs the new `documents.review` ability assigned to the intended reviewer and administrator. The updated `editorial:setup` command grants it on new teams.
2. Sign in as the editor. From the browser console on the same site's `/posts/create` page, use the actual team ID in this example. Keep the same idempotency key only when retrying the same submission.

```js
const team = 1;
const submission = {
    key: 'INV-27', category: 'Supplies', amount: 125000,
    attachment: btoa('Invoice 27, Rp 125000')
};
const headers = {
    Accept: 'application/json', 'Content-Type': 'application/json',
    RequestVerificationToken: document.querySelector('[name="__RequestVerificationToken"]').value,
    'Idempotency-Key': crypto.randomUUID()
};
const send = body => fetch('/api/v1/teams/' + team + '/documents',
    { method: 'POST', headers, body: JSON.stringify(body) });
console.log(await (await send(submission)).json());
console.log(await (await send(submission)).json());
console.log((await send({ ...submission, amount: 0 })).status);
```

The first two responses have the same subject. The third returns 409. A new submission with the same document key and applicant creates a separate revision. Use a new idempotency key for it. The example limits decoded files to 1,000,000 bytes. It treats attachments as untrusted binary downloads. Use a private disk and add scanning before allowing uploads in production.

3. Open `/editorial/1/operations` as the reviewer in a second session. Open an attachment, enter a reason and approve, reject or return the request. A reviewer cannot decide their own submission. Try a second decision from an old tab to see the conflict. Approval publishes that exact revision and records an activity and a database notification. The applicant sees only their own documents unless they have review permission.
4. Under **Document reports**, choose published documents, pending reviews or visible history. Then choose a grouping and optional column dimension, a measure and an optional exact row filter. Save a private report and download the current results as XLSX, HTML or PDF. The pivot includes row and column subtotals. **Queue report** stores a private ticket for 15 minutes. A database queue selects the database cache by default. Set operations.report_store to override the store. Use a private shared store for separate workers. Reopening the same team page restores the latest unexpired ticket. The approval queue displays 50 rows per page and looks up the preceding visible revision by owner and document key across pages. The worker rechecks the panel, team and user. Collection checks the current result against the original digest. The sample computes from current authorized rows again on download. Concurrent changes can affect the result.
5. Under **Personal dashboard**, add a dated task, move it to a lane or assign a parent and dependency. Use **Apply dates and links** to apply the current form inputs to an existing task. Disabling the planner prevents task writes from old tabs. The plugin list shows installed IDs, versions, status and declared plugin dependencies. An administrator can disable the planner for the entire team. Drag a card between lanes, search or expand the hierarchy, and move a schedule bar in 24-pixel increments. The Shift button also works with a keyboard. The team admin can publish a default layout and restore up to ten saved themes. Drag widget headings to reorder them and toggle full width per widget. Custom hex colors require a contrast ratio of at least 4.5 to 1 against the selected black or white background. Reset clears personal theme and ordering overrides.
6. The demo admin can edit or reset the queue and report headings. Missing Indonesian entries use the English file until an override is published. In Testing or Development the **Editor support** link opens a separate read-only view of the editor's document titles. Re-enter the operator password and supply a reason. The operator must hold `roles.manage` and the editor must lack it. The view checks both permissions on each request and expires after ten minutes. Start and stop events are audited. The rest of the application continues to act as the operator.
7. Search the 50 latest visible document names in the assistant. Follow a source link to its revision. The sample extracts matching titles locally and audits requests without logging prompts. Reviewers can preview and confirm a private draft. The sample keeps the latest draft in a per-reviewer setting.

<a name="team-requests"></a>

## Team requests

In Development or Testing, open **Team requests** on the operations page or visit `/_tools/1` with the correct team ID. The server checks a verified session and team membership on every data request. The [controller](../samples/SampleApp/app/Http/Controllers/ToolsController.cs) accepts JSON with a CSRF token. The attachment upload uses multipart form data.

1. As admin, add fields, set a required field and move fields with the keyboard or drag and drop. A conditional field must follow its parent. The preview is local. Publish to create an immutable schema version. A stale publication returns 409.
2. As a member, submit a request. Unknown and hidden fields return 422 even with an empty value. The answer and its inbox row commit together. Authors can retrieve their own answer and its original schema through `GET /_tools/{teamId}/answers/{id}`.
3. As reviewer, open an answer with Enter in the ID column. Paste one or more notes within the loaded window. A locked column rejects the batch. A stale row returns 409, rolls back every edit and reloads the current rows. Review the refreshed values before retrying.
4. Under **Document decision rules**, the admin chooses which outcomes notify an applicant. Each action has a server-defined condition. Simulate approval, return or rejection before publishing. Without a published recipe only approval sends a notification. The event ID is the revision subject. Successful steps are skipped on retry. Inspect `Recipe.History` for outcomes. The attempts table excludes inputs and exception text.
5. Mention another member in a comment. The database notification commits with the comment. A SignalR broadcast follows commit and requires a connected client. The database remains the source of truth after a disconnect.
6. An admin can upload a team file of up to 1,000,000 bytes. Members can list and download files in that shared collection. Private document revisions remain subject to their own access policy. The original applicant can restore a revision as a new submission for review.

<a name="reports-and-translations"></a>

### Reports and translations

The document query reads batches of 500 in descending ID order. A report accepts up to 10,000 matching rows and 1,000 pivot cells. HTML, XLSX and PDF share line rounding, group subtotals and the grand total. The final file is buffered in the ticket store. **Cancel report** revokes access immediately. The worker checks the ticket between batches and before publishing. Save a report, configure `operations__daily_team` and `operations__daily_user` with the numeric IDs and run the scheduler to queue that member's saved selection daily. Collect within 15 minutes. Remove both settings to stop scheduling.

The sample reads [English defaults](../samples/SampleApp/lang/operations.en.json) and [Indonesian labels](../samples/SampleApp/lang/operations.id.json) at startup. Restart after changing the files. Database overrides are scoped by team and locale. `Catalog.Resolve` bypasses the local cache so a separate worker sees committed changes. Reset retains the revision counter.

<a name="local-report-measurements"></a>

### Local report measurements

Run `dotnet run --project tests/Operations.Benchmarks -c Release`. The in-memory fixture performs zero database queries. It uses 10,000 rows, 1,000 pivot cells, five warmups and 40 timed iterations. On the same Windows host the pivot median moved from 2.480 ms to 2.531 ms with 277,248 allocated bytes per operation in both runs. The XLSX median moved from 5.002 ms to 6.943 ms and allocations grew from 1,329,032 to 1,513,104 bytes. The second export includes 100 additional subtotal rows. These figures exclude database and queue latency.

<a name="extending-the-operations-dashboard"></a>

## Extending the operations dashboard

Run migrations before enabling this release. The first visit imports legacy personal cards from the `operations.cards` setting into `planner_cards`. Keep the original setting for rollback. Later edits update only the table, so export newer changes before reverting. A unique workspace and card key prevents duplicates. One revision per workspace protects ordering and parent changes in a transaction. The board shows 20 cards per lane. The tree reads expanded branches and searches up to 100 matches with ancestors. The schedule shows 31 calendar dates, including tasks that overlap the window. Dates have no time zone conversion. Changes validate the full personal graph, so keep very large project plans outside this example.

- To use a resource board, assign [ResourceBoard<T>](../src/DotBlaze.Panel.Operations/PlannerStore.cs) to `Workspace.Board`. Provide an authorized, ordered page query, a projection to `BoardItem`, a tenant-scoped lookup, a transition policy and a conditional write. The write receives the expected revision and target position. Apply any workflow transition and reorder in that transaction. Return false on a revision conflict. The personal tree and schedule still use personal cards.
- Use `Workspace.MayUseWidget` for built-in widget access. Register custom widgets through `Workspace.Widgets` with unique IDs and trusted HTML renderers. The [editorial example](../samples/SampleApp/app/Editorial/EditorialTools.cs) offers a review count only to reviewers. Permission checks precede rendering on every request.
- Register [PlannerPlugin](../src/DotBlaze.Panel.Operations/Dashboard.cs) alongside OperationsPlugin for a team switch. Plugins implementing `IManagedPlugin` declare required plugin IDs and implement their own scoped switch. Enforce the switch at each plugin endpoint and job. Other plugins are listed read-only. Registration changes require an application restart.

<a name="api-and-data-packages"></a>

## API and data packages

Run `dotnet run --no-build -- openapi:json` in SampleApp. The command describes explicitly versioned routes using `[Contract]` JSON schemas. Inspect [the route definitions](../samples/SampleApp/routes/api.cs) and [the controller](../samples/SampleApp/app/Http/Controllers/Api/DocumentsController.cs). GET v1 projects identity and workflow state. GET v2 also returns amounts, categories and publication status. Both use the same team check. Older unversioned routes continue to work.

Use `new ApiResource<Post>(p => new { p.Id, p.Title })` to expose an explicit set of fields. Call `One(post)`, `Many(posts)` or `Page(paginator)`. Page responses separate `data`, `meta` and `links`. Load relations with `With` before projecting them. For tracked posts, `ApiResource<Post>.WhenLoaded(post, nameof(Post.User), () => post.User!.Name)` returns null without invoking the callback when the navigation is unloaded.

Pass a UTC retirement date as `sunset` and a local path or HTTP(S) URL as `successor` to `Route.Version`. Both appear in `route:list` and in the response headers `Sunset` and `Link` with relation `successor-version`. See the [pagination and replay tests](../tests/SampleApp.Tests/CoreContractTest.cs).

Use the `ValidationError` named argument on `[Contract]` when an endpoint returns a custom 422 body. The [contract test](../tests/SampleApp.Tests/OperationsTest.cs) parses the generated OpenAPI document and checks actual 200, 401, 403 and 422 responses.

Register `Idempotency.CreateTable()` in one application migration. Place the route middleware after authentication. Its callback must reauthorize the current subject, tenant and endpoint on every request. The sample stores successful JSON responses up to 1 MiB for 24 hours. Expired entries are replaced on key reuse. Schedule cleanup of unused expired rows. Keep the middleware outside any existing transaction. The database transaction covers the receipt and database mutation. Files and external calls need separate recovery. Inspect unreferenced files after interrupted writes.

- [Workflow](../src/DotBlaze.Workflow/Workflow.cs) accepts explicit transition rules. [Documents](../src/DotBlaze.Document/Document.cs) demonstrates version checks, publication and restoration. Construct services from server-resolved identities. Authorize upload and deletion before calling [MediaLibrary](../src/DotBlaze.MediaLibrary/MediaLibrary.cs). Use `AttachImage` for a WebP thumbnail and run `Purge` with a grace cutoff. Run `Orphans.Scan` only on a private media disk dedicated to this database. Review the candidates and pause uploads before `Orphans.Remove`. The scan checks every tenant.
- [Scout](scout.md) supports memory, SQL databases, Meilisearch, Typesense, Algolia, Elasticsearch and OpenSearch. Follow the [working example](scout.md#complete-example) to reload results with current tenant and permission checks. Run the [Scout migration](scout.md#database) before using the database driver.
- [Excel](../src/DotBlaze.Excel/Excel.cs) handles plain CSV and one XLSX worksheet. Formula cells are rejected. `TabularFile.Import` yields failed rows and expects the save callback to return a validation message or null. Only retry the failed rows. [Report](../src/DotBlaze.Report/Report.cs) defaults to 10,000 input rows and 1,000 pivot cells. [Pdf](../src/DotBlaze.Pdf/Pdf.cs) renders single-line Latin-1 strings using Courier. For self-contained HTML or Blade and Unicode fonts, use `HtmlPdf.Render` or `HtmlPdf.View` with a trusted Node working directory containing Playwright and Chromium. Embed fonts or install them on the worker. External requests and scripts are disabled. The built-in report PDF still uses the text renderer.

<a name="business-operations"></a>

## Business operations

- [Webhook](../src/DotBlaze.Webhook/Webhook.cs) expects a provider-specific verifier of the original bytes. Include tenant and provider in the source. Enqueue inside the business transaction. A scheduled worker calls `Drain` for due rows. Inspect `History` for delivery outcomes. Use `Recent(destination, failuresOnly: true)` to list failed deliveries without the payload. After five attempts, review before replaying. Configure a fixed HTTPS destination map on the server. The default HTTP client disables redirects. Retain this restriction when supplying a custom transport. Treat delivery as at least once. Limit replay to operators.
- [Cashier](../src/DotBlaze.Cashier/Sandbox.cs) includes a local simulator. Run `Checkout`, then `Transition` and pass its payload and receipt to `Billing.Receive`. Call `Reconcile` after a missed event. No money moves. [StripeGateway](../src/DotBlaze.Cashier/StripeGateway.cs) accepts a Stripe test secret and webhook signing secret from the host. Keep them outside source control. Bind each customer and subscription to the authenticated tenant, select prices on the server and use stable operation keys for Checkout and cancellation. Send unmodified webhook bytes and the signature header to `Receive`. It verifies the signature, checks the host's mapping and retrieves the current subscription with its latest invoice. Apply the billing_subscriptions migration and reconcile every existing subscription. Active(customer, subscription) checks an individual subscription. Active(customer) checks any paid subscription and falls back to the old account only when no subscription rows exist. Live-mode keys and events are rejected.
- [Pennant](../src/DotBlaze.Pennant/Pennant.cs) uses Settings for rollout decisions. Continue to apply Policy. [Impersonate](../src/DotBlaze.Impersonate/Impersonate.cs) supplies a short-lived read-only context. The host checks reauthentication, privilege and target eligibility, renders a banner and calls `Current(sensitive: true)` on sensitive actions. Auth retains the operator identity. Do not enable this in an application with unguarded sensitive routes.
- [Backup](../src/DotBlaze.Backup/Commands.cs) adds `backup:snapshot <sqlite-file> <private-disk> <archive-directory>` and `backup:restore <snapshot-directory> <new-target>`. Pause writes and keep archives outside the disk. Restore only trusted snapshots to an absent path. Check the restored database and files before switching environments. The manifest detects corruption. Run `backup:status <archive> --hours=24` for a nonzero exit on a missing, damaged or stale backup. Preview `backup:prune <archive> --keep=7` before adding `--apply`. Use `Replica.Upload` with a private storage disk and retain its returned receipt separately for `Replica.Restore`. Configure encryption on the destination.
- [Automation](../src/DotBlaze.Automation/Automation.cs) maps named events to typed handlers with `Triggers<T>`. Recipe steps run in database transactions. Recursion into the same scope is rejected. Use `simulate: true` for a dry run. Bind the packaged `editRecipe` module to `Builder<T>` using only host-authorized steps. Publishing is revision checked. Rebuild the step catalog for the current actor on each request. [LocalizationManager](../src/DotBlaze.LocalizationManager/LocalizationManager.cs) accepts application dictionaries and exposes revisioned overrides for entries with matching tokens. Use `Catalog.FromJson` and `ExportJson` for flat dictionaries with application-controlled streams.

<a name="visual-tools-and-opt-in-integrations"></a>

## Visual tools and opt-in integrations

- Run `dotnet run -- ui layout list` or `dotnet run -- ui theme list`. Preview shell, sidebar or centered layouts and teal, indigo or slate themes with `ui layout add sidebar --dry-run` or `ui theme add slate --dry-run`. Omit the preview flag to install. Review edited files before using `--force`. Rebuild CSS after adding the theme.
- Start SampleApp with `APP_ENV=Development` or `Testing`. Sign in with a verified account. Try `/_playground` for compiled components. The [Blade editor extension](blade.md) is maintained separately.
- [FormBuilder](../src/DotBlaze.FormBuilder) and [DataGrid](../src/DotBlaze.DataGrid) ship ES modules under the package's `assets` directory. Connect `editForm` to an authorized publish handler returning the next revision. Use `Store` and `Find` for revisioned answers or supply a `Submit` callback. Resolve the form scope on the server and check access before accepting a response ID. Connect `mountGrid` to scoped window reads and a transactional batch endpoint that checks permissions and row versions. See [browser fixtures](../tests/Browser/operations.e2e.js).
- [Generate a Vue or React starter](#spa-starters) with DotBlaze Visit or Inertia.
- The original [Visit](../src/DotBlaze/Http/Visit.cs) clients remain at `/_visit/vue` and `/_visit/react`. Each reloads on a stale asset version and consumes flash data after a successful write.
- The public offline example at `/offline/index.html` registers a worker scoped to that directory. Unregister the worker and remove its cache when retiring the example.
- [Passport](../src/DotBlaze.Passport/Passport.cs) integrates OpenIddict. Configure EF Core with `UseOpenIddict()`, apply its migrations, supply signing and encryption credentials, enable authentication and implement authenticated consent. The [protocol test](../tests/SampleApp.Tests/OperationsTest.Protocol.cs) uses ephemeral credentials and the [consent handler](../src/DotBlaze.Passport/Consent.cs). Resolve the subject from the authenticated session and authorize the client and scopes again on POST.
- [AI.Panel](../src/DotBlaze.AI.Panel) accepts a quota check, permission-filtered search and a summarizer. `Reader.Ask` accepts a nonblank query up to 200 characters. It selects up to five same-tenant sources with local paths, passes up to 256 characters per title to the summarizer and returns up to 2,000 characters plus distinct source links. With no eligible sources it returns an empty result and skips the summarizer. Use `Reader.WithAgent` with a fresh agent per request and disable prompt logging. Render the summary as plain text. Draft confirmation requires the same session, actor and tenant plus a fresh permission check.

<a name="spa-starters"></a>

## Vue and React starters

Use matching builds of the CLI, template and framework, Node.js and a configured SQLite connection. Choose one client per new application. The `vue` and `react` options use DotBlaze Visit. The `inertia-vue` and `inertia-react` options use the Inertia v2 adapters. Run the following in a clean parent directory.

```shell
dotblaze new Orders --spa=inertia-vue
cd Orders
npm install
npm run build
npm --prefix client ci
npm --prefix client run build
dotblaze migrate
dotblaze serve
```

Register, verify the account and visit the root URL. Submit an empty post to see the validation error. Enter a title and body, create a post, then edit and delete it. To try React, use `--spa=inertia-react` with a different project name. The [starter test](../tests/Browser/spa.e2e.js) also checks history, sign-out, session expiry and asset updates.

In SampleApp, build [the clients](../samples/Visits) with `npm ci` and `npm run build` in that directory. Sign in and open `/_visit/inertia-vue` or `/_visit/inertia-react`. For an existing app, compare the generated routes, model, policy and migration with your own. Keep account management on the Blade routes and check the client profile and save URLs.

The [controller](../samples/SampleApp/app/Http/Controllers/VisitController.cs) calls [Inertia.Page](../src/DotBlaze/Http/Inertia.cs) with a component name, props factory, local script path and version. The initial HTML contains an encoded page object. Visits with `X-Inertia: true` receive JSON. A stale GET version returns 409 with `X-Inertia-Location` before consuming flash data. Partial reloads for the current component filter top-level props after evaluation. Every response includes errors and a CSRF token in the page props. The client sends the token as `RequestVerificationToken`. Use `Inertia.SeeOther` to return a local 303 redirect after a write or validation error. Keep authorization in the controller and policy. This example covers client-side rendering and partial reloads. It has no server-side JavaScript renderer or deferred prop scheduler.

<a name="backend-integration"></a>

## Backend integration

- [Sitemap](../src/DotBlaze.Sitemap) writes `sitemap.xml` and numbered XML files. Pass a directory, an absolute HTTP or HTTPS root ending in a slash and an asynchronous sequence of `Page` records to `Generator.Generate`. Only public, published URLs under that root are included. The default is 10,000 URLs per file.

- See [Scout imports](scout.md#import) for tenant filtering, batching and cancellation.
- Use `TabularFile.WriteTo(stream, headers, rows, format, token)` for incremental exports. Discard partial output on cancellation.
- Configure `HtmlPdf` with `new PageOptions("A5", 12, true, "Arial")` for landscape A5 with 12 mm margins. Set `DBZ_PLAYWRIGHT_DIR` to the absolute path of `tests/Browser` after installing Playwright and Chromium to run the two-page invoice test.
- Register `@addTagHelper *, DotBlaze.SEO` in Razor imports and use `<dbz-seo metadata="Model.Metadata" canonical="Model.Canonical" kind="Article" page-title="{{ Model.Title }}" />` for the head and JSON-LD. Missing or blank titles and descriptions use the site defaults.
- Use `Library.QueueImage` with a private disk shared by the web host and worker. Register `ThumbnailJob` on the worker. It skips detached and already converted assets. Use `Library.List` for ordered, authorized collection pages.
- Set `Workspace.Webhook` to a server-controlled destination name and endpoint. Allocate a different name per tenant. Operators with configuration permission can inspect recent deliveries and retry failures subject to backoff.
- For local billing tests, inject a simulated HTTP transport as in [ReleaseTest](../tests/SampleApp.Tests/ReleaseTest.cs). Pass a stable operation key to `RefundPayment` and `ChangePrice`. Supply amounts in minor units and choose prices and proration on the server.
- Use `Snapshot.FromDump` with an already consistent native dump stream. Restore to an empty staging directory, verify the snapshot and import `database.dump` using the database vendor's tools. The local S3 emulator requires `Chunked = false` on the S3 filesystem. Keep the default for AWS.
- The [protocol test](../tests/SampleApp.Tests/OperationsTest.Protocol.cs) uses Duende IdentityModel with TestServer and over loopback HTTPS. The latter trusts only the temporary test certificate.

<a name="deployment"></a>

## Deployment

Run migrations for `automation_attempts` and the SampleApp `editorial_inbox`. Keep the original `automation_steps` receipts when upgrading. Existing recipes use the same ordered list of registered action IDs. Reverting the app can leave both new tables in place. Stop the scheduler and drain queued work before changing workers. Disable the team tools by removing their route group or running outside Development and Testing.

The [acceptance tests](../tests/SampleApp.Tests/OperationsTest.Acceptance.cs) include a 10,000-row inbox, a concurrent review and a tool-free AI fixture. Follow the [integration and device checks](integration-checks.md) for local OAuth and S3 services, opt-in provider tests and offline checks on a phone.

Use a disposable environment for these previews. Back up the database and private disk before migrating. Stop workers, disable routes and remove plugin registration before removing optional packages. Keep the data and migrations until the rollback window closes. The existing Actions package now requires the matching Excel package. Run `dotnet test DotBlaze.slnx` and the [operations scenarios](../tests/SampleApp.Tests/OperationsTest.cs) when upgrading.
