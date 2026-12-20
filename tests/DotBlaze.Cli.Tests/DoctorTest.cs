using System.Text.Json;

namespace DotBlaze.Cli.Tests;

public sealed class DoctorTest
{
    [Fact]
    public async Task Json_diagnostics_are_read_only_and_redact_configuration()
    {
        using var app = new TempApp();
        Directory.CreateDirectory(Path.Combine(app.Dir, "storage"));
        Directory.CreateDirectory(Path.Combine(app.Dir, "wwwroot/build"));
        File.WriteAllText(Path.Combine(app.Dir, "wwwroot/build/app.css"), "body{}");
        File.WriteAllText(Path.Combine(app.Dir, ".env"), "APP_KEY=never-print-this\nDB_PASSWORD=also-secret");
        var files = Directory.GetFiles(app.Dir, "*", SearchOption.AllDirectories);
        var result = await app.Cli("doctor", "--json");
        Assert.DoesNotContain("never-print-this", result.Output);
        Assert.DoesNotContain("also-secret", result.Output);
        Assert.True(result.Code == 0, result.Output);
        var report = JsonDocument.Parse(result.Output).RootElement;
        Assert.True(report.GetProperty("ok").GetBoolean());
        Assert.Contains(report.GetProperty("checks").EnumerateArray(), row =>
            row.GetProperty("name").GetString() == "migrations" && row.GetProperty("status").GetString() == "skipped");
        Assert.Equal(files.Order(), Directory.GetFiles(app.Dir, "*", SearchOption.AllDirectories).Order());
        File.WriteAllText(Path.Combine(app.Dir, "Blog.csproj"), "<Project><PackageReference Include=\"DotBlaze\" Version=\"secret\">");
        result = await app.Cli("doctor", "--json");
        Assert.Equal(1, result.Code);
        Assert.DoesNotContain("secret", result.Output);
        Assert.False(JsonDocument.Parse(result.Output).RootElement.GetProperty("ok").GetBoolean());
    }

    [Fact]
    public async Task Outside_an_application_returns_a_structured_error()
    {
        var buffer = new StringWriter();
        var code = await global::DotBlaze.Cli.Cli.Execute(["doctor", "--json"], Path.GetTempPath(), buffer, TextWriter.Null);
        Assert.Equal(1, code);
        Assert.Contains("project", buffer.ToString());
        Assert.False(JsonDocument.Parse(buffer.ToString()).RootElement.GetProperty("ok").GetBoolean());
    }
}
