using System.Net;
using DotBlaze;
using DotBlaze.Panel;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using CustomPage = DotBlaze.Panel.Pages.Page;

namespace SampleApp.Tests;

public sealed record DynamicPageSettings(string Slug);

public sealed class DynamicPageApp(string slug = "laporan-penjualan/{department}", bool duplicate = false) : BlogApp
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureTestServices(services =>
        {
            services.AddSingleton(new DynamicPageSettings(slug));
            var panel = DotBlaze.Panel.Panel.Make().Id("dynamic").Path("dynamic")
                .Access(_ => Task.FromResult(Auth.Check()))
                .Pages(typeof(DepartmentReport), typeof(ReportSummary));
            if (duplicate) panel.Pages(typeof(DuplicateReport));
            services.AddPanel(panel);
        });
    }
}

public sealed class DepartmentReport(DynamicPageSettings settings, IHttpContextAccessor accessor) : CustomPage
{
    public override string Slug => settings.Slug;
    public override string Title => "Department: " + department;
    public override string? Subheading => accessor.HttpContext!.Request.RouteValues["id"]?.ToString() ?? "No report selected";
    string? department;
    public override Task<bool> CanAccess() => Task.FromResult(
        accessor.HttpContext!.Request.RouteValues["department"]?.ToString() != "private");
    public override Task Mount()
    {
        department = accessor.HttpContext!.Request.RouteValues["department"]?.ToString();
        return Task.CompletedTask;
    }
}

public sealed class ReportSummary : CustomPage
{
    public override string Slug => "laporan-penjualan/summary";
    public override string Title => "All departments";
}

public sealed class DuplicateReport : CustomPage
{
    public override string Slug => "laporan-penjualan/{other}";
}

[Collection("app")]
public sealed class PanelDynamicPageTest
{
    [Fact]
    public async Task Dynamic_pages_read_route_values_enforce_access_and_skip_navigation()
    {
        await using var app = new DynamicPageApp();
        await app.InitializeAsync();
        var browser = await app.SignUp("dynamic-page@example.test");
        var home = await browser.GetStringAsync("/dynamic");
        Assert.Contains("href=\"/dynamic/laporan-penjualan/summary\"", home);
        Assert.DoesNotContain("{department}", home);
        var sales = await browser.GetStringAsync("/dynamic/laporan-penjualan/sales");
        Assert.Contains("Department: sales</h1>", sales);
        Assert.DoesNotMatch("href=\"[^\"]*\\{department\\}", sales);
        var finance = await browser.GetStringAsync("/dynamic/laporan-penjualan/finance");
        Assert.Contains("Department: finance</h1>", finance);
        Assert.Equal(HttpStatusCode.Forbidden, (await browser.GetAsync("/dynamic/laporan-penjualan/private")).StatusCode);
        Assert.NotEqual(HttpStatusCode.OK, (await browser.GetAsync("/dynamic/laporan-penjualan")).StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, (await app.Browser().GetAsync("/dynamic/laporan-penjualan/sales")).StatusCode);
        Assert.Contains("All departments</h1>", await browser.GetStringAsync("/dynamic/laporan-penjualan/summary"));
    }

    [Fact]
    public async Task Multiple_parameters_and_named_url_generation_work()
    {
        await using var app = new DynamicPageApp("laporan-penjualan/{department}/detail/{id}");
        await app.InitializeAsync();
        var browser = await app.SignUp("dynamic-detail@example.test");
        var url = await app.Run(() => Task.FromResult(URL.Route(
            "panel.dynamic.page-laporan-penjualan/{department}/detail/{id}",
            new { department = "sales", id = "report-42" }, absolute: false)));
        Assert.Equal("/dynamic/laporan-penjualan/sales/detail/report-42", url);
        var html = await browser.GetStringAsync(url);
        Assert.Contains("Department: sales</h1>", html);
        Assert.Contains("report-42", html);
        Assert.DoesNotMatch("href=\"[^\"]*\\{(?:department|id)\\}", html);
        Assert.NotEqual(HttpStatusCode.OK, (await browser.GetAsync("/dynamic/laporan-penjualan/sales/detail")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await browser.GetAsync("/dynamic/laporan-penjualan/private/detail/report-42")).StatusCode);
    }

    [Theory]
    [InlineData("laporan-penjualan/{department}/detail/{id?}", "/dynamic/laporan-penjualan/sales/detail")]
    [InlineData("laporan-penjualan/{id?}", "/dynamic/laporan-penjualan")]
    public async Task Optional_final_parameter_matches_and_generates_urls_with_or_without_value(string slug, string path)
    {
        await using var app = new DynamicPageApp(slug);
        await app.InitializeAsync();
        var browser = await app.SignUp("optional-page@example.test");
        var hasDepartment = slug.Contains("{department}");
        var values = new Dictionary<string, object?>();
        if (hasDepartment) values["department"] = "sales";
        var route = "panel.dynamic.page-" + slug;
        var withoutId = await app.Run(() => Task.FromResult(URL.Route(route, values, absolute: false)));
        Assert.Equal(path, withoutId);
        var html = await browser.GetStringAsync(withoutId);
        Assert.Contains("No report selected", html);
        Assert.DoesNotMatch("href=\"[^\"]*\\{", html);
        values["id"] = "report-42";
        var withId = await app.Run(() => Task.FromResult(URL.Route(route, values, absolute: false)));
        Assert.Equal(path + "/report-42", withId);
        Assert.Contains("report-42", await browser.GetStringAsync(withId));
        Assert.Contains("All departments</h1>", await browser.GetStringAsync("/dynamic/laporan-penjualan/summary"));
        if (hasDepartment)
        {
            Assert.Contains("Department: sales</h1>", html);
            Assert.Equal(HttpStatusCode.Forbidden, (await browser.GetAsync("/dynamic/laporan-penjualan/private/detail")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await browser.GetAsync("/dynamic/laporan-penjualan/private/detail/report-42")).StatusCode);
        }
    }

    [Fact]
    public void Equivalent_parameter_patterns_are_rejected_at_startup()
    {
        using var app = new DynamicPageApp(duplicate: true);
        Assert.Throws<InvalidOperationException>(() => app.CreateClient());
    }

    [Theory]
    [InlineData("{department}")]
    [InlineData("reports/{department?}/detail")]
    [InlineData("reports/{department?}/{id}")]
    [InlineData("reports/{department?}/{id?}")]
    [InlineData("reports/{department}/{Department?}")]
    [InlineData("reports/{controller?}")]
    [InlineData("reports/{tenant?}")]
    [InlineData("reports/{department:int}")]
    [InlineData("reports/{*department}")]
    [InlineData("reports/{department}/{department}")]
    [InlineData("reports/{department}/{Department}")]
    [InlineData("reports/{controller}")]
    [InlineData("reports/{action}")]
    [InlineData("reports/{dotblaze_controller}")]
    [InlineData("reports/{tenant}")]
    [InlineData("assets/{department}")]
    [InlineData("reports//{department}")]
    [InlineData("reports/{department}\n")]
    public void Invalid_page_patterns_are_rejected_at_startup(string slug)
    {
        using var app = new DynamicPageApp(slug);
        Assert.Throws<InvalidOperationException>(() => app.CreateClient());
    }
}
