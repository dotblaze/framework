using System.Diagnostics;
using System.Text;

namespace DotBlaze.Pdf;

/// <summary>Optional Node + Playwright renderer for trusted, self-contained Blade layouts.</summary>
public sealed class HtmlPdf(string workingDirectory)
{
    public async Task<byte[]> View(IViewRenderer views, string name, object model, CancellationToken token = default) =>
        await Render(await views.Render(name, model), token);

    public async Task<byte[]> Render(string html, CancellationToken token = default)
    {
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
                ArgumentList = { "-e", Script }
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
            await page.setContent('<meta http-equiv="Content-Security-Policy" content="default-src \'none\'; style-src \'unsafe-inline\'; img-src data:; font-src data:">' + html);
            process.stdout.write(await page.pdf({format:'A4', printBackground:true, preferCSSPageSize:true}));
          } finally { await browser.close(); }
        })().catch(e => { console.error(e.message); process.exitCode = 1; });
        """;
}
