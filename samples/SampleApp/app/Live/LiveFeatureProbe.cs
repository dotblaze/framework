namespace SampleApp.LiveComponents;

/// <summary>Real HTTP/browser test fixture, exposed only by the Testing-only page.</summary>
public class LiveFeatureProbe : LiveComponent
{
    public int Count { get; set; }
    public bool Open { get; set; }
    public string Title { get; set; } = "Initial";
    public string Order { get; set; } = "";
    public int Initialized { get; set; }
    public int Intersections { get; set; }
    public string Report { get; set; } = "";
    public string CacheProof { get; set; } = "";
    int evaluations;
    public int Evaluations => evaluations;
    public int Double => Computed(() => { evaluations++; return Count * 2; });
    public override string Styles => ":scope { border: 3px solid rgb(10, 20, 30); } .probe-label { color: rgb(20, 80, 140); }";
    public void Increment() { Count++; ForgetComputed(nameof(Double)); }
    public void Initialize() => Initialized++;
    public void Intersect() => Intersections++;
    public void CheckCache()
    {
        var before = Double;
        var same = Double;
        Count++;
        ForgetComputed(nameof(Double));
        CacheProof = $"{before},{same},{Double},{Evaluations}";
    }
    public void Reorder(string id, int position) => Order = $"{id}:{position}";
    public void Export() => Download(System.Text.Encoding.UTF8.GetBytes($"count,{Count}\n"), "probe.csv", "text/csv");
    public async Task RunReport()
    {
        await Stream("report", "first\n", replace: true);
        await Task.Delay(600);
        await Stream("report", "second\n");
        Report = "done";
    }
}
