# Roadmap

- [Remaining verification](#known-gaps)

<a name="known-gaps"></a>

## Remaining verification

- [Hosted Algolia](integration-checks.md#providers) — Verify indexing, updates, tenant isolation and deletion on a disposable index.
- [Stripe test mode](integration-checks.md#providers) — Read an existing test subscription and verify the customer, invoice and billing status.
- [AWS S3](integration-checks.md#providers) — Restore a synthetic backup from a private bucket and verify both the SQLite row and the file.
- [OpenAI](integration-checks.md#providers) — Verify that a live summary of synthetic data preserves the permitted source link.
- [Physical devices](integration-checks.md#device) — Install the offline guide on a phone, disconnect, reopen it and check recovery after reconnecting.
