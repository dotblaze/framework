using System.Text;
using System.Text.Json;
using DotBlaze;
using DotBlaze.Document;
using DotBlaze.Panel.Operations;
using DotBlaze.Pdf;
using DotBlaze.Report;
using Microsoft.Extensions.DependencyInjection;
using SampleApp.Editorial;
using SampleApp.Models;

namespace SampleApp.Tests;

[Collection("app")]
public class ReportExportTest
{
    sealed class ReportApp(string? directory) : BlogApp
    {
        protected override string QueueConnection => "database";
        protected override void Settings(IDictionary<string, string?> settings)
        {
            base.Settings(settings);
            settings["operations:report_pdf_directory"] = directory;
        }
    }

    [Fact]
    public async Task Html_escapes_labels_and_cancelled_pdf_needs_no_browser()
    {
        Cell[] data = [new("Αθήνα", "<b>&", 2)];
        var html = Encoding.UTF8.GetString(Renderer.Export(data, "html").Content);
        Assert.Contains("Αθήνα", html);
        Assert.Contains("&lt;b&gt;&amp;", html);
        Assert.DoesNotContain("<b>", html);
        Assert.Throws<ArgumentException>(() => Renderer.Export(data, "pdf"));
        var renderer = new HtmlPdf("unused");
        await Assert.ThrowsAsync<OperationCanceledException>(() => renderer.Render(html, new(true)));
        await Assert.ThrowsAsync<OperationCanceledException>(() => Renderer.ExportPdfAsync(data, renderer, new(true)));
    }

    static async Task<(LiveDriver Page, long Team, long Author, HttpClient Browser)> OpenReport(ReportApp app)
    {
        await app.InitializeAsync();
        var author = await app.SignUp("author@reports.test");
        await app.SignUp("owner@reports.test");
        await app.SignUp("reviewer@reports.test");
        Task<long> Id(string name) => app.Run(async () => (await User.Where(u => u.Email == name + "@reports.test").FirstOrFail()).Id);
        var (a, b, c) = (await Id("owner"), await Id("author"), await Id("reviewer"));
        var team = (await app.Run(() => EditorialTeam.Seed("Reports", a, b, c))).TeamId;
        await app.Run(async () =>
        {
            var docs = new Documents(EditorialTeam.Scope(team), EditorialTeam.Subject(b), () => Task.FromResult(false), Storage.Fake());
            await docs.Submit("X", "Αθήνα", 1, new MemoryStream([1]));
            await docs.Submit("Y", "Αθήνα", 2, new MemoryStream([2]));
            await docs.Submit("X", "Books", 4, new MemoryStream([3]));
        });
        var page = await LiveDriver.Find(author, $"/editorial/{team}/operations", "panel::operations");
        (await page.Set(new { Source = "history", Column = "document" }, ("NextStep", []))).EnsureSuccessStatusCode();
        Assert.Matches(@"<tfoot>.*?Total</th>\s*<td>5</td>\s*<td>2</td>\s*<td>7</td>", page.Html);
        (await page.Call("NextStep")).EnsureSuccessStatusCode();
        return (page, team, b, author);
    }

    [Fact]
    public async Task Unconfigured_renderer_and_unsupported_text_return_guidance()
    {
        await using var app = new ReportApp(null);
        var (page, _, _, _) = await OpenReport(app);
        Assert.DoesNotContain("pdf-unicode", page.Html);
        (await page.Set(new { Format = "pdf-unicode" }, ("QueueReport", []))).EnsureSuccessStatusCode();
        Assert.Contains("Unicode PDF is disabled", page.Html);
        Assert.Null(page.Data["ReportTicket"]);
        (await page.Set(new { Format = "pdf" }, ("Export", []))).EnsureSuccessStatusCode();
        Assert.Contains("cannot display these labels", page.Html);
        Assert.Equal(JsonValueKind.Null, page.Effects.GetProperty("download").ValueKind);
        (await page.Call("QueueReport")).EnsureSuccessStatusCode();
        Assert.True(await app.Services.GetRequiredService<Worker>().RunNext("default"));
        (await page.Call("CollectReport")).EnsureSuccessStatusCode();
        Assert.Contains("cannot display these labels", page.Html);
        Assert.Equal(JsonValueKind.Null, page.Effects.GetProperty("download").ValueKind);
    }

    [IntegrationFact("DBZ_PLAYWRIGHT_DIR")]
    public async Task Unicode_report_downloads_match_preview_directly_and_through_worker()
    {
        await using var app = new ReportApp(Environment.GetEnvironmentVariable("DBZ_PLAYWRIGHT_DIR"));
        var (page, team, author, browser) = await OpenReport(app);
        Assert.Contains("pdf-unicode", page.Html);
        void CheckDownload()
        {
            var bytes = page.Effects.GetProperty("download").GetProperty("content").GetBytesFromBase64();
            using var pdf = UglyToad.PdfPig.PdfDocument.Open(bytes);
            var text = pdf.GetPage(1).Text;
            Assert.Contains("Αθήνα", text);
            Assert.Contains("Subtotal", text);
            Assert.Contains("Column total", text);
            Assert.Contains("5.00", text);
            Assert.Contains("7.00", text);
        }
        (await page.Set(new { Format = "pdf-unicode" }, ("Export", []))).EnsureSuccessStatusCode();
        CheckDownload();
        (await page.Call("QueueReport")).EnsureSuccessStatusCode();
        Assert.True(await app.Services.GetRequiredService<Worker>().RunNext("default"));
        (await page.Call("CollectReport")).EnsureSuccessStatusCode();
        CheckDownload();
        (await page.Call("SaveReport")).EnsureSuccessStatusCode();
        await app.Run(() => ReportJob.ScheduleSaved("editorial", team.ToString(), author.ToString()));
        Assert.True(await app.Services.GetRequiredService<Worker>().RunNext("default"));
        var ticket = page.Data["ReportTicket"]!.GetValue<string>();
        page = await LiveDriver.Find(browser, $"/editorial/{team}/operations", "panel::operations");
        Assert.NotEqual(ticket, page.Data["ReportTicket"]!.GetValue<string>());
        (await page.Call("CollectReport")).EnsureSuccessStatusCode();
        CheckDownload();
    }
}
