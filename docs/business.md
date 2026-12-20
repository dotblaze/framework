# Business libraries

- [Calculation and rendering](#calculation-and-rendering)
- [Scoped state](#scoped-state)

These packages are local previews for .NET 10. Use the same version as the framework. See [integration tests](../tests/SampleApp.Tests/BusinessTest.cs) for executable examples.

<a name="calculation-and-rendering"></a>

## Calculation and rendering

- **DotBlaze.Money** provides Amount with an uppercase three-letter currency code and precision from zero to six. Supply the precision for your currency. Arithmetic rounds ties away from zero. Exchange accepts a caller-supplied positive rate.
- **DotBlaze.Invoice** calculates subtotals and tax per line. NumberSeries.Issue reserves a number per scope and series and calls the persistence function in the same database transaction. Retry the operation on a stale revision. Keep external calls outside the callback.
- **DotBlaze.Recurring** computes zero-based occurrences from the original DateOnly anchor. A January 31 monthly schedule returns February 28 or 29 and then March 31. The [SampleApp monthly ledger](../samples/SampleApp/app/Editorial/MonthlyLedger.cs) uses the scheduler, invoice number series and a transactional cursor. Set `operations__billing_team`, `operations__billing_start` (YYYY-MM-DD) and `operations__monthly_idr` to enable it. Keep the original date and rate fixed for this series. It posts up to twelve due months per run, records an audit entry and never charges a card. Remove the settings to stop.
- **DotBlaze.Geography** calculates great-circle distances in kilometers and provides `HttpGeocoder` for a host-controlled HTTPS endpoint. Pass a client with redirects disabled, a timeout and provider authentication. The adapter posts a JSON address and accepts latitude and longitude numbers or a JSON null for no match. In SampleApp set `operations__geocoder_url` to a trusted HTTPS endpoint and run `dotnet run -- editorial:locate Jakarta`. Use public place names because the command sends its argument to the configured service.
- **DotBlaze.Barcode** produces QR PNGs with QRCoder. Ean13Modules validates the input checksum and returns 95 binary modules. Add quiet zones when rendering.

~~~csharp
using DotBlaze.Invoice;
using DotBlaze.Money;
using DotBlaze.Recurring;

var total = Calculator.Calculate([new Line("Book", new Amount(10.01m, "USD"), 2, .1m)]);
var march = new Recurrence(new DateOnly(2024, 1, 31), Period.Month).Occurrence(2);
~~~

<a name="scoped-state"></a>

## Scoped state

Install the Settings migration and resolve scope, keys, actor and authorization callbacks on the server. Use stable lowercase identifiers compatible with Settings. Bind each resource to its own key and check access on every request. Avoid storing secrets or unrestricted model snapshots.

- **DotBlaze.Revision** stores explicit JSON snapshots. Restore appends a revision. The host applies snapshots to models.
- **DotBlaze.Comments** stores up to 100 comments per discussion. Mention IDs are checked with the supplied predicate. The [team example](operations.md#team-requests) delivers a database notice and broadcasts after commit.
- **DotBlaze.Notice** stores the latest announcement with a per-actor receipt. Publishing a new revision requires a new acknowledgement.

Use the existing [Socialite drivers](../src/DotBlaze/Auth/Socialite.cs) for social login and [ActivityLog](../src/DotBlaze.ActivityLog/Activity.cs) for audit events. Configure access policies and retention for your application.
