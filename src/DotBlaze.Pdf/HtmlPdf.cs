using System.Diagnostics;
using System.Text;

namespace DotBlaze.Pdf;

/// <summary>Optional Node + Playwright renderer for trusted, self-contained Blade layouts.</summary>
public sealed record PageOptions(string Format = "A4", int MarginMm = 0, bool Landscape = false, string Font = "sans-serif");

public sealed class HtmlPdf(string workingDirectory, PageOptions? options = null)
{
    public async Task<byte[]> View(IViewRenderer views, string name, object model, CancellationToken token = default) =>
        await Render(await views.Render(name, model), token);

    public async Task<byte[]> Render(string html, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        var page = options ?? new();
        if (page.Format is not ("A3" or "A4" or "A5" or "Letter" or "Legal") || page.MarginMm is < 0 or > 50 ||
            !System.Text.RegularExpressions.Regex.IsMatch(page.Font, @"\A[\p{L}0-9 _-]{1,64}\z")) throw new ArgumentException("Invalid page settings.");
        if (html.Length > 2_000_000) throw new ArgumentException("HTML exceeds the render limit.");
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(30));
        using var process = new System.Diagnostics.Process
        {
            StartInfo = new ProcessStartInfo("node")
            {
                WorkingDirectory = Path.GetFullPath(workingDirectory),
                RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardInputEncoding = new UTF8Encoding(false), UseShellExecute = false, CreateNoWindow = true,
                ArgumentList = { "-e", Script, System.Text.Json.JsonSerializer.Serialize(page) }
            }
        };
        process.Start();
        try
        {
            var error = process.StandardError.ReadToEndAsync(deadline.Token);
            using var output = new MemoryStream();
            var copy = process.StandardOutput.BaseStream.CopyToAsync(output, deadline.Token);
            await process.StandardInput.WriteAsync(html.AsMemory(), deadline.Token);
            process.StandardInput.Close();
            await process.WaitForExitAsync(deadline.Token);
            await copy;
            if (process.ExitCode != 0) throw new InvalidOperationException("PDF renderer failed. " + await error);
            return output.ToArray();
        }
        finally { if (!process.HasExited) process.Kill(entireProcessTree: true); }
    }

    const string Script = """
        const {chromium} = require('playwright');
        (async () => {
          const html = require('fs').readFileSync(0, 'utf8');
          const browser = await chromium.launch();
          try {
            const page = await browser.newPage({javaScriptEnabled:false, offline:true, serviceWorkers:'block'});
            await page.route('**/*', route => route.abort());
            const options = JSON.parse(process.argv[1]);
            await page.setContent('<meta http-equiv="Content-Security-Policy" content="default-src \'none\'; style-src \'unsafe-inline\'; img-src data:; font-src data:">' + '<style>body {font-family:' + options.Font + ', sans-serif}</style>' + html);
            const size = options.MarginMm + 'mm';
            process.stdout.write(await page.pdf({format:options.Format, landscape:options.Landscape,
                margin:{top:size,bottom:size,left:size,right:size}, printBackground:true, preferCSSPageSize:true}));
          } finally { await browser.close(); }
        })().catch(e => { console.error(e.message); process.exitCode = 1; });
        """;
}
