# Application package deployment checks

These checks cover the [application packages](package-directory.md#application-packages) in a combined .NET 10 consumer, SQLite and selected application scenarios. Review the deployment-specific checks before enabling each feature in a real application.

## Run the checks

From the repository root, run the following with Python 3 and the .NET 10 SDK or a compatible newer SDK.

```shell
dotnet test tests/SampleApp.Tests -c Release --logger "trx;LogFileName=application-packages.trx" --results-directory TestResults
python tests/application-packages-smoke.py --trx TestResults/application-packages.trx
```

The script checks the test report against the table below. Missing, skipped and failed scenarios fail the check. It packs the source projects with a unique prerelease version, installs the catalog in a disposable application, loads the public types and checks packaged editor assets. It then applies migrations twice, rolls back the batch and applies it again using a temporary SQLite file. Omit `--trx` to run the package and migration checks alone. No packages are published.

## Deployment review

Each row names one required regression scenario. Some scenarios exercise multiple packages together. These tests do not establish production capacity, provider compatibility or a safe rollback of existing customer data.

| Package | Verify in the target environment | Required regression |
|---|---|---|
| DotBlaze.Money | Confirm currency precision and rounding at import and export boundaries. | `BusinessTest.Currency_tax_calendar_distance_and_codes` |
| DotBlaze.Invoice | Persist the number and document in one transaction and retry conflicting series updates. | `BusinessTest.Scoped_history_discussions_and_receipts` |
| DotBlaze.Recurring | Rehearse missed and repeated runs across month ends in the business timezone. | `BusinessTest.Geocoder_and_monthly_posting_use_host_configuration` |
| DotBlaze.Geography | Set provider timeouts and check behavior when no coordinates are returned. | `BusinessTest.Geocoder_and_monthly_posting_use_host_configuration` |
| DotBlaze.Barcode | Scan real printed labels and verify the expected payload and check digit. | `BusinessTest.Currency_tax_calendar_distance_and_codes` |
| DotBlaze.Revision | Restrict history and restore actions by tenant and reject stale saves. | `BusinessTest.Scoped_history_discussions_and_receipts` |
| DotBlaze.Comments | Recheck membership for readers, writers and mention recipients. | `BusinessTest.Scoped_history_discussions_and_receipts` |
| DotBlaze.Notice | Confirm publisher privileges and reset acknowledgements on revision. | `BusinessTest.Scoped_history_discussions_and_receipts` |
| DotBlaze.Scout | Exercise the deployed driver with tenant filtering, paging, removal and reindexing. | `ScoutDatabaseTest.Database_batches_handle_cancellation_and_repeated_imports` |
| DotBlaze.OpenApi | Compare real authenticated responses and replay behavior with the exported contract. | `OperationsTest.Api_replays_authorized_submissions_and_panel_uses_current_revision` |
| DotBlaze.MediaLibrary | Verify private disk access and cleanup when a write or conversion fails. | `ReleaseTest.Rollback_cleans_original_and_image_conversion_runs_after_commit` |
| DotBlaze.Excel | Bound workbook sizes and confirm formula-like values remain literal. | `OperationsTest.Formats_preserve_the_same_total_and_literal_cells` |
| DotBlaze.Pdf | Check installed fonts and browser isolation on every worker using Unicode output. | `ReportExportTest.Html_escapes_labels_and_cancelled_pdf_needs_no_browser` |
| DotBlaze.Workflow | Run competing approvals on the production database engine in staging. | `OperationsTest.Concurrent_decisions_commit_one_transition` |
| DotBlaze.Document | Bind approvals, files and restore operations to the intended revision. | `OperationsTest.Workflow_binds_files_and_decisions_to_one_revision` |
| DotBlaze.Report | Compare export totals with scoped data at the configured size limit. | `OperationsTest.Pivot_exports_include_sparse_row_and_column_totals_in_every_format` |
| DotBlaze.Webhook | Check retries after worker interruption and inspect the failed delivery queue. | `ReleaseTest.Webhook_recovers_expired_attempts_without_automatic_replay` |
| DotBlaze.Cashier | Follow the [billing rollout](cashier.md#stripe-modes) and reconcile each subscription. | `ReleaseTest.Stripe_isolates_entitlements_and_signed_event_receipts_by_mode` |
| DotBlaze.Pennant | Confirm rollout scope and verify that the flag can be disabled immediately. | `OperationsTest.Flags_translations_and_versioned_forms` |
| DotBlaze.Backup | Restore to a separate environment and compare database and private files. | `OperationsTest.Restore_checks_database_files_and_integrity` |
| DotBlaze.Passkeys | Register and log in on the production domain with the devices your users have. | `PasskeyTest.A_passkey_registers_logs_in_and_confirms_the_password` |
| DotBlaze.Impersonate | Exercise permission revocation, read-only restrictions, audit records and expiry. | `EditorialTest.Support_rechecks_privileges_and_audits_expiry_and_revocation` |
| DotBlaze.LocalizationManager | Export and reload overrides from another worker and verify placeholders. | `OperationsTest.Catalog_preserves_free_text_keys_case_and_existing_overrides` |
| DotBlaze.Sitemap | Check generated URLs for drafts and private routes. | `OperationsTest.Public_metadata_and_sitemap_are_scoped` |
| DotBlaze.SEO | Inspect canonical URLs and escaping of user-authored metadata. | `BackendTest.Article_tag_emits_encoded_metadata_without_wrapper` |
| DotBlaze.Automation | Rehearse duplicate events, retries and recursive actions. | `OperationsTest.Automation_rejects_reentry_across_input_types_and_restores_scope` |
| DotBlaze.FormBuilder | Read historical submissions after a new form version is published. | `OperationsTest.Form_names_and_immutable_versions_are_independent` |
| DotBlaze.DataGrid | Test conflicting edits and enforce permissions for every pasted row. | `OperationsTest.Automation_and_grid_are_bounded` |
| DotBlaze.Passport | Check production certificates, redirect registration, consent and PKCE enforcement. | `OperationsTest.Passport_code_exchange_requires_consent_registered_redirect_and_pkce` |
| DotBlaze.AI.Panel | Review provider data handling and verify source visibility after permission changes. | `OperationsTest.Assistant_treats_titles_as_data_and_filters_links_before_inference` |
| DotBlaze.Panel.Operations | Verify queue and shared cache configuration and revoke access before collection. | `ReportWorkerTest.Worker_does_not_publish_after_membership_is_revoked` |

Before an upgrade, restore a recent backup in staging and run the [deployment checks](operations.md#deployment) with the target database, workers and storage. Disable affected routes and drain jobs before reverting code. Preserve the database and private files until recovery is verified. The automated rollback runs only on a new empty database.
