using DotBlaze.Report;
using System.Diagnostics;

var rows = Enumerable.Range(0, 10_000).Select(i => new Row("team" + (i % 100), "month" + (i / 100 % 10), i)).ToArray();
var dataset = new Dataset<Row>(() => Task.FromResult<IEnumerable<Row>>(rows),
    new() { ["team"] = r => r.Team, ["month"] = r => r.Month }, r => r.Amount);
var cells = await dataset.Pivot(new("team"), "month");
if (cells.Length != 1000 || cells.Sum(x => x.Value) != 49_995_000m) throw new Exception("Unexpected fixture.");
await Measure("pivot", () => dataset.Pivot(new("team"), "month"));
await Measure("xlsx", () => Task.FromResult(Renderer.Export(cells, "xlsx")));

static async Task Measure<T>(string operation, Func<Task<T>> work)
{
    for (var i = 0; i < 5; i++) await work();
    double[] samples = new double[40];
    var before = GC.GetTotalAllocatedBytes(true);
    for (var i = 0; i < samples.Length; i++)
    {
        var start = Stopwatch.GetTimestamp();
        await work();
        samples[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
    }
    var bytes = (GC.GetTotalAllocatedBytes(true) - before) / samples.Length;
    Array.Sort(samples);
    Console.WriteLine($"{operation} median {(samples[19] + samples[20]) / 2:F3} ms, p95 {samples[37]:F3} ms, allocated {bytes} B/op");
}

record Row(string Team, string Month, decimal Amount);
