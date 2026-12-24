# Roadmap

- [Not Built Yet](#not-built-yet)
- [Remaining verification](#known-gaps)

<a name="not-built-yet"></a>

## Not Built Yet

Laravel features without a DotBlaze equivalent. The list shows what is missing, not what is scheduled.

| Area | Missing |
|---|---|
| Notifications | Push (FCM, web push) and chat channels other than Slack; add your own with a [custom channel](notifications.md#custom-channels) |
| Mail | The Cloudflare transport |
| Queues | Beanstalkd |
| Storage | FTP, scoped, and read-only disks |
| Database | `schema:dump`, JSON where clauses |
| Cache | `Cache::flexible` (stale-while-revalidate) |
| HTTP and routing | `Concurrency`, `defer()`, subdomain routing |
| Blade | `@props`, `@aware`, `@pushOnce`, `@each`, and custom directives, see [differences](blade.md#differences-from-laravel) |
| Commands | `env:encrypt`, `model:show`, `about` |
| Development | A Docker environment (Sail), a browser testing package (Dusk), an MCP server for coding assistants (Boost) |

<a name="known-gaps"></a>

## Remaining verification

- [Hosted Algolia](integration-checks.md#providers) — Verify indexing, updates, tenant isolation and deletion on a disposable index.
- [Stripe test mode](integration-checks.md#providers) — Read an existing test subscription and verify the customer, invoice and billing status.
- [Paddle sandbox](cashier.md#paddle) — Complete a purchase, a renewal and a cancellation, and verify the signed notifications.
- Mail and message providers — Send one message each through Postmark, Resend, Mailgun, SES, Slack and Vonage; the tests use fakes and Moto.
- [AWS S3](integration-checks.md#providers) — Restore a synthetic backup from a private bucket and verify both the SQLite row and the file.
- [OpenAI](integration-checks.md#providers) — Verify that a live summary of synthetic data preserves the permitted source link.
- [Physical devices](integration-checks.md#device) — Install the offline guide on a phone, disconnect, reopen it and check recovery after reconnecting.
