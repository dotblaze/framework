using System.Diagnostics;
using System.Text.Json;
using System.Xml.Linq;

namespace DotBlaze.Cli;

internal static class Doctor
{
    record Result(string Name, string Status, string Advice);

    internal static async Task<int> Run(string[] args, string cwd, TextWriter output)
    {
        List<Result> checks = [];
        void Check(string key, bool ok, string fix) => checks.Add(new(key, ok ? "ok" : "error", ok ? "" : fix));
        void Skip(string key, string reason) => checks.Add(new(key, "skipped", reason));
        var json = args.Contains("--json");
        if (args.Any(a => a is not ("--json" or "--connect")))
            Check("arguments", false, "Use doctor [--json] [--connect].");
        else try
        {
            var project = AppProject.Find(cwd);
            Check("project", project != null, "Run inside a DotBlaze application.");
            var sdk = await Execute(cwd, "--version");
            Check("sdk", sdk.Code == 0 && int.TryParse(sdk.Text.Trim().Split('.')[0], out var major) && major >= 10,
                "Install a .NET SDK supporting net10.0 and check global.json.");
            if (project != null)
            {
                var dir = project.Directory;
                var xml = XDocument.Load(project.Path);
                var versions = xml.Descendants("PackageReference").Where(p => ((string?)p.Attribute("Include")) is string name
                    && (name == "DotBlaze" || name.StartsWith("DotBlaze.", StringComparison.Ordinal)))
                    .Select(p => (string?)p.Attribute("Version") ?? p.Element("Version")?.Value).ToList();
                if (versions.Count == 0 || versions.Any(v => v == null || v.Contains('$'))) Skip("packages", "Verify project references or centrally managed versions.");
                else Check("packages", versions.Distinct().Count() == 1, "Align all DotBlaze package versions.");
                var file = Path.Combine(dir, ".env");
                var key = Environment.GetEnvironmentVariable("APP_KEY");
                if (string.IsNullOrWhiteSpace(key) && File.Exists(file))
                    key = File.ReadLines(file).LastOrDefault(l => l.StartsWith("APP_KEY=", StringComparison.Ordinal))?[8..].Trim().Trim('"', '\'');
                Check("configuration", !string.IsNullOrWhiteSpace(key), "Set APP_KEY in the environment or .env.");
                if (File.Exists(Path.Combine(dir, "package.json")))
                    Check("assets", File.Exists(Path.Combine(dir, "wwwroot/build/manifest.json")) ||
                        File.Exists(Path.Combine(dir, "wwwroot/build/.vite/manifest.json")) ||
                        File.Exists(Path.Combine(dir, "wwwroot/build/app.css")), "Build frontend assets with npm run build.");
                else Skip("assets", "No frontend package.");
                var storage = Path.Combine(dir, "storage");
                if (!Directory.Exists(storage)) Check("storage", false, "Create the storage directory and grant the application write access.");
                else if (!OperatingSystem.IsWindows())
                    Check("storage", access(storage, 3) == 0, "Grant storage write and traversal access.");
                else Check("storage", WindowsCanWrite(storage), "Grant storage write access.");
                if (args.Contains("--connect"))
                {
                    var result = await Execute(dir, "run", "--no-build", "--no-launch-profile", "--project", project.Path, "--", "doctor:database");
                    Check("migrations", result.Code == 0 && result.Text.Contains("Pending migrations: 0"),
                        result.Code == 2 ? "Review and apply pending migrations." : "Build the application and check database access and migration history.");
                }
                else Skip("migrations", "Use --connect to check the prebuilt application.");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Xml.XmlException or System.ComponentModel.Win32Exception)
        {
            Check("inspection", false, "Check SDK availability, project XML and read permissions.");
        }

        var ok = checks.All(c => c.Status != "error");
        if (json) output.WriteLine(JsonSerializer.Serialize(new { version = 1, ok, checks }, JsonSerializerOptions.Web));
        else foreach (var check in checks) output.WriteLine($"[{check.Status}] {check.Name} {check.Advice}".TrimEnd());
        return ok ? 0 : 1;
    }

    [System.Runtime.InteropServices.DllImport("libc", SetLastError = true)]
    static extern int access(string path, int mode);

    [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    static extern Microsoft.Win32.SafeHandles.SafeFileHandle CreateFile(string name, uint access, uint share,
        IntPtr attributes, uint disposition, uint flags, IntPtr template);

    static bool WindowsCanWrite(string directory)
    {
        // OPEN_EXISTING + FILE_ADD_FILE checks the current token without creating a probe file.
        using var handle = CreateFile(directory, 2, 7, IntPtr.Zero, 3, 0x02000000, IntPtr.Zero);
        return !handle.IsInvalid;
    }

    static async Task<(int Code, string Text)> Execute(string cwd, params string[] args)
    {
        var info = new ProcessStartInfo("dotnet") { WorkingDirectory = cwd, UseShellExecute = false,
            CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var arg in args) info.ArgumentList.Add(arg);
        using var process = Process.Start(info)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        try { await process.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException) { process.Kill(entireProcessTree: true); return (1, ""); }
        await stderr;
        return (process.ExitCode, await stdout);
    }
}
