using DotBlaze;
using DotBlaze.Money;
using DotBlaze.Invoice;
using DotBlaze.Geography;
using DotBlaze.Recurring;
using DotBlaze.Settings;

namespace SampleApp.Tests;

[Collection("app")]
public class BusinessTest(BlogApp app) : IClassFixture<BlogApp>
{
    sealed class PlaceSearch(string response) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Equal("https://geocoding-api.open-meteo.com/v1/search?count=1&name=A%20%26%20B",
                request.RequestUri!.AbsoluteUri);
            return Task.FromResult(new HttpResponseMessage { Content = new StringContent(response) });
        }
    }

    [Fact]
    public async Task Open_meteo_preserves_place_names_and_distinguishes_missing_and_incomplete_results()
    {
        async Task<Point?> Locate(string payload)
        {
            using var client = new HttpClient(new PlaceSearch(payload));
            return await new OpenMeteoGeocoder(client).Locate(" A & B ");
        }

        Assert.Equal(new Point(-6.2, 106.8), await Locate("""{"results":[{"latitude":-6.2,"longitude":106.8}]}"""));
        Assert.Null(await Locate("{}"));
        Assert.Null(await Locate("""{"results":[]}"""));
        await Assert.ThrowsAsync<InvalidDataException>(() => Locate("""{"results":[{"latitude":0}]}"""));
    }

    sealed class GeoTransport : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Contains("Jakarta", await request.Content!.ReadAsStringAsync(token));
            return new() { Content = new StringContent("""{"latitude":-6.2,"longitude":106.8}""") };
        }
    }

    [Fact]
    public async Task Geocoder_and_monthly_posting_use_host_configuration()
    {
        using var client = new HttpClient(new GeoTransport());
        var geo = new HttpGeocoder(client, new("https://geo.example.test/find"));
        Assert.Equal(new Point(-6.2, 106.8), await geo.Locate("Jakarta"));
        await app.SignUp("billing@monthly.test");
        await app.Run(async () =>
        {
            var user = (await Models.User.Where(u => u.Email == "billing@monthly.test").FirstOrFail()).Id;
            var team = new Editorial.EditorialTeam { Name = "Billing", AdminId = user, EditorId = user, ReviewerId = user };
            await team.Save();
            var ledger = new Editorial.MonthlyLedger(team.Id, new(2024, 1, 31), 150000);
            await ledger.PostThrough(new(2024, 2, 29));
            await ledger.PostThrough(new(2024, 2, 29));
            var scope = Editorial.EditorialTeam.Scope(team.Id);
            Assert.Equal(2, (await new Setting<int>("monthly.posted", 0, scope: scope).Read()).Value);
            var feb = (await new Setting<Editorial.LedgerEntry?>("monthly.20240229", null, scope: scope).Read()).Value;
            Assert.Equal(150000m, feb!.Amount);
            Assert.Equal(2, feb.Number);
        });
    }

    [Fact]
    public void Currency_tax_calendar_distance_and_codes()
    {
        Assert.Equal(95, DotBlaze.Barcode.Codes.Ean13Modules("4006381333931").Length);
        Assert.Throws<ArgumentException>(() => DotBlaze.Barcode.Codes.Ean13Modules("4006381333930"));
        var price = new Amount(10.005m, "USD");
        Assert.Equal(10.01m, price.Value);
        Assert.Equal(150150m, price.Exchange("IDR", 15000, 0).Value);
        Assert.Throws<ArgumentException>(() => { _ = price + new Amount(1, "EUR"); });
        var totals = Calculator.Calculate([new("Book", price, 2, .1m)]);
        Assert.Equal(22.02m, totals.Gross.Value);
        var monthly = new Recurrence(new(2024, 1, 31), Period.Month);
        Assert.Equal(new DateOnly(2024, 2, 29), monthly.Occurrence(1));
        Assert.Equal(new DateOnly(2024, 3, 31), monthly.Occurrence(2));
        Assert.InRange(new Point(0, 179).KilometersTo(new(0, -179)), 222, 223);
        Assert.Throws<ArgumentOutOfRangeException>(() => new Point(double.NaN, 1));
        Assert.Equal(new byte[] { 137, 80, 78, 71 }, DotBlaze.Barcode.Codes.QrPng("INV-42")[..4]);
    }

    [Fact]
    public Task Scoped_history_discussions_and_receipts() => app.Run(async () =>
    {
        var series = new NumberSeries("company", "orders");
        Line[] items = [new("Test", new(100, "IDR", 0), 1, 0)];
        await Assert.ThrowsAsync<IOException>(() => series.Issue(items, (_, _) => throw new IOException()));
        await series.Issue(items, (number, totals) =>
        {
            Assert.Equal(1, number);
            Assert.Equal(100m, totals.Gross.Value);
            return Task.CompletedTask;
        });
        var allow = true;
        Task<bool> Allowed() => Task.FromResult(allow);
        var history = new DotBlaze.Revision.History<string>("company", "draft", Allowed);
        await history.Save("a", 0);
        await history.Save("b", 1);
        await history.Restore(1, 2);
        Assert.Equal("a", await history.Read(3));
        await Assert.ThrowsAsync<StaleSettingException>(() => history.Restore(1, 2));
        var thread = new DotBlaze.Comments.Discussion("company", "topic", "alice", Allowed, id => Task.FromResult(id == "bob"));
        await thread.Add("Review", 0, "bob");
        await Assert.ThrowsAsync<AuthorizationException>(() => thread.Add("Hello", 1, "outsider"));
        Assert.Single((await thread.Read()).Value);
        DotBlaze.Notice.Board For(string actor) => new("company", "policy", actor, Allowed, Allowed);
        var notice = For("alice");
        await notice.Publish("Version 1", 0);
        await notice.Acknowledge(1);
        Assert.True((await notice.Read())!.Acknowledged);
        Assert.False((await For("bob").Read())!.Acknowledged);
        await notice.Publish("Version 2", 1);
        Assert.False((await notice.Read())!.Acknowledged);
        await Assert.ThrowsAsync<StaleSettingException>(() => notice.Acknowledge(1));
        allow = false;
        await Assert.ThrowsAsync<AuthorizationException>(() => history.Read(1));
        await Assert.ThrowsAsync<AuthorizationException>(() => thread.Read());
        await Assert.ThrowsAsync<AuthorizationException>(() => notice.Read());
    });
}
