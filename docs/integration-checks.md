# Integration and device checks

- [Local OAuth and backup restore](#local)
- [Hosted providers](#providers)
- [Offline guide on a phone](#device)

Run .NET commands from the repository root with the .NET 10 SDK and the repository dependencies restored. Use isolated test resources. The tests read process environment variables. Set only the switches for the checks you intend to run. A skipped test provides no evidence about the provider.

<a name="local"></a>

## Local OAuth and backup restore

The [SQLite CI job](../.github/workflows/ci.yml) starts Keycloak and Moto on loopback. Both tests also passed locally on Windows. Neither requires production credentials.

For the [OAuth test](../tests/SampleApp.Tests/OperationsTest.Keycloak.cs), use Docker and the [disposable realm](../tests/SampleApp.Tests/keycloak-realm.json). This Bash example uses a random host port and removes the test container on exit.

```bash
(
  set -eu
  kc=$(docker run -d --rm -p 127.0.0.1::8080 \
    -v "$PWD/tests/SampleApp.Tests/keycloak-realm.json:/opt/keycloak/data/import/dotblaze-realm.json:ro" \
    quay.io/keycloak/keycloak:26.3.5 start-dev --import-realm)
  trap 'docker rm -f "$kc" >/dev/null 2>&1 || true' EXIT
  export DBZ_TEST_KEYCLOAK=1
  export DBZ_KEYCLOAK_PORT=$(docker port "$kc" 8080/tcp | cut -d: -f2)
  curl --retry 60 --retry-delay 2 --retry-all-errors -fsS \
    "http://127.0.0.1:$DBZ_KEYCLOAK_PORT/realms/dotblaze/.well-known/openid-configuration" -o /dev/null
  dotnet test tests/SampleApp.Tests --filter FullyQualifiedName~External_oauth_code_flow_with_keycloak
)
```

The test signs in through the Keycloak login form, exchanges the authorization code, checks the returned identity and rejects a second use of the callback state. The embedded client and password are local fixtures. Keep the realm isolated.

For the [replica test](../tests/SampleApp.Tests/OperationsTest.External.cs), start a disposable Moto server in a separate terminal with `pipx run --spec "moto[server]==5.1.17" moto_server -H 127.0.0.1 -p 9000`. With the AWS CLI installed, create the test bucket in Moto and run the test.

```bash
(
  set -eu
  export AWS_ACCESS_KEY_ID=test AWS_SECRET_ACCESS_KEY=test AWS_DEFAULT_REGION=us-east-1
  export DOTBLAZE_TEST_S3_ENDPOINT=http://127.0.0.1:9000 DBZ_LOCAL_RESTORE=1
  aws --endpoint-url "$DOTBLAZE_TEST_S3_ENDPOINT" s3 mb s3://dotblaze
  dotnet test tests/SampleApp.Tests --filter FullyQualifiedName~Local_replica_round_trip
)
```

Expect the restored file to contain `sample invoice` and the restored SQLite database to contain invoice 27. The test verifies the snapshot and deletes the remote object in a cleanup block. Stop Moto after the check. The emulator exercises the storage adapter. AWS permissions, region and lifecycle rules need a separate run.

<a name="providers"></a>

## Hosted providers

Set the indicated switch to `1` and inject its variables from a secret store. Choose an isolated index, account or bucket. Run one [provider test](../tests/SampleApp.Tests/OperationsTest.External.cs) at a time by replacing the method name in this command.

```shell
dotnet test tests/SampleApp.Tests --filter FullyQualifiedName~Live_geocoder_locates_a_public_city
```

| Switch and required configuration | Test method | Expected result and side effects |
|---|---|---|
| `DBZ_LIVE_GEOCODING` | `Live_geocoder_locates_a_public_city` | Sends the public name Jakarta to Open-Meteo and checks a distance of at most 50 km from the reference point. |
| `DBZ_LIVE_ALGOLIA`, `DBZ_ALGOLIA_APP`, `DBZ_ALGOLIA_INDEX`, `DBZ_ALGOLIA_KEY` | `Hosted_algolia_indexes_updates_and_removes_scoped_records` | Configure the [tenant facet](scout.md#algolia) and allow search, write and delete on the test index. Inserts two scoped records, waits for search visibility, updates one and checks deletion and isolation. Requests cleanup for both IDs. |
| `DBZ_LIVE_STRIPE_TEST`, `DBZ_STRIPE_TEST_KEY`, `DBZ_STRIPE_CUSTOMER`, `DBZ_STRIPE_SUBSCRIPTION` | `Stripe_test_mode_reads_an_existing_subscription` | Provide an `sk_test_` key and a matching test customer and subscription with an invoice. Reads the subscription and checks the mapped invoice and status. No checkout, cancellation or payment is initiated. |
| `DBZ_STRIPE_TEST_CHECKOUT`, `DBZ_STRIPE_TEST_KEY`, `DBZ_STRIPE_CUSTOMER`, `DBZ_STRIPE_TEST_PRICE` | `Stripe_test_checkout_reuses_one_session_on_retry` | Use a test key, test customer and recurring test price. Creates one test Checkout Session, retries with the same key and checks the same session ID. Leaves the session open to expire. No payment is submitted. |
| `DBZ_LIVE_S3`, `DBZ_RESTORE_TEST_BUCKET`, AWS SDK credentials and region | `Private_cloud_replica_round_trip` | Uses regional AWS S3 and a private bucket. Allow put, get and delete under `dotblaze-tests/backups/`. Checks the same restored contents as Moto. Versioned buckets can retain previous versions after deletion. |
| `DOTBLAZE_LIVE_AI`, `OPENAI_API_KEY` | `Live_provider_summarizes_synthetic_titles` | Sends a synthetic invoice title to OpenAI and checks the summary and its source link. This request is billable. Set `DOTBLAZE_LIVE_OPENAI_MODEL` to override the default model. |

A missing switch skips that test. An enabled check with a missing required variable produces a configuration error. If a write test is interrupted, inspect the disposable index or bucket for leftover records. The public geocoder check passed against Open-Meteo. The hosted Algolia, Stripe, AWS and OpenAI checks remain unverified in this checkout.

<a name="device"></a>

## Offline guide on a phone

The [browser suite](../tests/Browser/operations.e2e.js) checks the manifest, installation diagnostics, user switching, offline reload and exclusion of dynamic pages from the public cache. The [device script](../tests/Browser/offline.device.js) also ran in desktop Chromium with a simulated disconnection. A physical phone is still required for device verification.

Use a dedicated Android test phone with USB debugging enabled and Chrome open. Start SampleApp on `http://127.0.0.1:5077` in Testing with a disposable database. Install the browser test dependencies with `npm install --prefix tests/Browser`. With Android platform tools installed and a single authorized phone attached, run these commands from the repository root. Use free port numbers and remove the two forwards afterwards.

```bash
(
  set -eu
  adb reverse --no-rebind tcp:5077 tcp:5077
  trap 'adb reverse --remove tcp:5077' EXIT
  adb forward --no-rebind tcp:9222 localabstract:chrome_devtools_remote
  trap 'adb forward --remove tcp:9222; adb reverse --remove tcp:5077' EXIT
  BASE_URL=http://127.0.0.1:5077 DEVICE_CDP_PORT=9222 node tests/Browser/offline.device.js
)
```

Expect a passing message with the phone's browser identification. The script checks the worker scope and four public assets, simulates a network outage in its own tab, reloads the guide and verifies that an API response is unavailable. It leaves the public worker and cache in the test profile. Clear site data after testing.

For a real disconnect on Android or iOS, open `/offline/index.html` on an isolated HTTPS deployment. Install it on the home screen, open it online, turn off Wi-Fi and mobile data, then reopen the guide. Expect the offline message and no cached sign-in or account data. Reconnect and verify that the status returns to Online. Record the device, OS, browser version and result before marking it verified.
