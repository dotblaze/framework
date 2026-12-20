# Business libraries

These packages are local previews for .NET 10. Use the same version as the framework. See [integration tests](../tests/SampleApp.Tests/BusinessTest.cs) for executable examples.

## Calculation and rendering

- **DotBlaze.Money** provides Amount with an uppercase three-letter currency code and precision from zero to six. Supply the precision for your currency. Arithmetic rounds ties away from zero. Exchange accepts a caller-supplied positive rate.
- **DotBlaze.Invoice** calculates subtotals and tax per line. NumberSeries.Issue reserves a number per scope and series and calls the persistence function in the same database transaction. Retry the operation on a stale revision. Keep external calls outside the callback.
- **DotBlaze.Recurring** computes zero-based occurrences from the original DateOnly anchor. A January 31 monthly schedule returns February 28 or 29 and then March 31. The host handles execution.
- **DotBlaze.Geography** calculates great-circle distances in kilometers and defines IGeocoder for a host provider.
- **DotBlaze.Barcode** produces QR PNGs with QRCoder. Ean13Modules validates the input checksum and returns 95 binary modules. Add quiet zones when rendering.

~~~csharp
using DotBlaze.Invoice;
using DotBlaze.Money;
using DotBlaze.Recurring;

var total = Calculator.Calculate([new Line("Book", new Amount(10.01m, "USD"), 2, .1m)]);
var march = new Recurrence(new DateOnly(2024, 1, 31), Period.Month).Occurrence(2);
~~~

## Scoped state

Install the Settings migration and resolve scope, keys, actor and authorization callbacks on the server. Use stable lowercase identifiers compatible with Settings. Bind each resource to its own key and check access on every request. Avoid storing secrets or unrestricted model snapshots.

- **DotBlaze.Revision** stores explicit JSON snapshots. Restore appends a revision. The host applies snapshots to models.
- **DotBlaze.Comments** stores up to 100 comments per discussion. Mention IDs are checked with the supplied predicate. The host handles notifications.
- **DotBlaze.Notice** stores the latest announcement with a per-actor receipt. Publishing a new revision requires a new acknowledgement.

Use the existing [Socialite drivers](../src/DotBlaze/Auth/Socialite.cs) for social login and [ActivityLog](../src/DotBlaze.ActivityLog/Activity.cs) for audit events. Configure access policies and retention for your application.
