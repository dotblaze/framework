# Roadmap

- [Not Built Yet](#not-built-yet)
- [Remaining verification](#known-gaps)

<a name="not-built-yet"></a>

## Not Built Yet

Laravel features without a DotBlaze equivalent. The list shows what is missing, not what is scheduled.

| Area | Missing |
|---|---|
| Authentication | Passkeys (WebAuthn), several guards, `logoutOtherDevices` |
| Frontend | Typed routes for TypeScript (Wayfinder), live validation of form requests from the client (Precognition) |
| Notifications | Slack, SMS, chat and push channels; add your own with a [custom channel](notifications.md#custom-channels) |
| Mail | API transports (SES, Mailgun, Postmark, Resend) and failover; SMTP and [custom transports](mail.md#custom-transports) work |
| Queues | SQS and other hosted queues, encrypted jobs, the `ThrottlesExceptions` middleware |
| Storage | Azure Blob Storage and SFTP disks |
| Billing | Cashier for Paddle |
| Database | Separate read and write connections, encrypted casts, `Prunable`, `schema:dump`, JSON where clauses |
| Cache | `Cache::flexible` (stale-while-revalidate) |
| HTTP and routing | `Concurrency`, `defer()`, subdomain routing |
| Blade | `@props`, `@aware`, `@pushOnce`, `@each`, and custom directives, see [differences](blade.md#differences-from-laravel) |
| Commands | `env:encrypt`, `model:show`, `about` |
| Development | A Docker environment (Sail), a browser testing package (Dusk), an MCP server for coding assistants (Boost) |

<a name="known-gaps"></a>

## Remaining verification

- [Hosted Algolia](integration-checks.md#providers) — Verify indexing, updates, tenant isolation and deletion on a disposable index.
- [Stripe test mode](integration-checks.md#providers) — Read an existing test subscription and verify the customer, invoice and billing status.
- [AWS S3](integration-checks.md#providers) — Restore a synthetic backup from a private bucket and verify both the SQLite row and the file.
- [OpenAI](integration-checks.md#providers) — Verify that a live summary of synthetic data preserves the permitted source link.
- [Physical devices](integration-checks.md#device) — Install the offline guide on a phone, disconnect, reopen it and check recovery after reconnecting.
