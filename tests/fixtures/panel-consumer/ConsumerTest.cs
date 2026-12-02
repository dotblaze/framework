using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Consumer.Models;
using DotBlaze;
using DotBlaze.Panel;
using DotBlaze.Testing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

public sealed class ConsumerTest
{
    [Fact]
    public async Task Generated_resource_and_packed_views_live_assets_and_typed_fields_work_without_source_references()
    {
        using var app = new TestApp<Program>();
        await app.Run(() => DB.Connection().Context.Database.EnsureCreatedAsync());
        var user = await app.Run(async () => { var u = new User(); await u.Save(); return u; });
        var browser = app.Client().ActingAs(user);
        (await browser.Get("/admin")).AssertForbidden();
        app.Services.GetRequiredService<PanelOptions>().CanAccess = _ => Task.FromResult(true);
        (await browser.Get("/admin/assets/panel.css")).AssertOk();
        (await browser.Get("/admin/assets/panel.js")).AssertOk();
        var form = await browser.Get("/admin/products/create");
        form.AssertOk();
        Assert.Contains("panel::resource-page", WebUtility.HtmlDecode(form.Body));
        Assert.DoesNotContain("name=\"Secret\"", form.Body);
        var match = Regex.Match(form.Body, "live:snapshot=\"([^\"]*)\" live:checksum=\"([^\"]*)\"");
        Assert.True(match.Success);
        var snapshot = WebUtility.HtmlDecode(match.Groups[1].Value);
        var checksum = WebUtility.HtmlDecode(match.Groups[2].Value);
        var invalid = await browser.PostJson("/_live/update", new
        {
            snapshot, checksum,
            updates = new Dictionary<string, object?> { ["Data.Name"] = "Packed product", ["Data.Price"] = "not-a-number" },
            calls = new[] { new { method = "Save", @params = Array.Empty<object>() } }
        });
        invalid.AssertOk();
        Assert.Contains("valid number", invalid.Json()!["html"]!.GetValue<string>());
        Assert.Equal(0, await app.Run(() => Product.Query().Count()));
        snapshot = invalid.Json()!["snapshot"]!.GetValue<string>();
        checksum = invalid.Json()!["checksum"]!.GetValue<string>();
        var saved = await browser.PostJson("/_live/update", new
        {
            snapshot, checksum,
            updates = new Dictionary<string, object?> { ["Data.Name"] = "Packed product", ["Data.Price"] = "12.50", ["Data.Stock"] = "", ["Data.IsActive"] = true, ["Data.AvailableOn"] = "2026-12-01" },
            calls = new[] { new { method = "Save", @params = Array.Empty<object>() } }
        });
        saved.AssertOk();
        Assert.Equal("/admin/products", saved.Json()!["effects"]!["redirect"]!.GetValue<string>());
        var product = await app.Run(() => Product.Query().FirstOrFail());
        Assert.Equal(12.5m, product.Price);
        Assert.Null(product.Stock);
        Assert.True(product.IsActive);
        Assert.Equal(new DateOnly(2026, 12, 1), product.AvailableOn);
        Assert.Equal("server-owned", product.Secret);
        Assert.NotEqual(Guid.Empty, product.Id);
        (await browser.Get($"/admin/products/{product.Id}/edit")).AssertOk();
        (await browser.Get($"/admin/products/{product.Id}")).AssertOk();
        (await browser.Post($"/admin/products/{product.Id}/edit", new { Name = "Changed", Price = "25.75", IsActive = "false", Stock = "8", AvailableOn = "", Secret = "forged" })).AssertRedirect("/admin/products");
        product = await app.Run(() => Product.FindOrFail(product.Id));
        Assert.Equal(25.75m, product.Price);
        Assert.False(product.IsActive);
        Assert.Equal(8, product.Stock);
        Assert.Null(product.AvailableOn);
        Assert.Equal("server-owned", product.Secret);
    }
}
