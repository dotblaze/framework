namespace SampleApp.LiveComponents;

/// <summary>Exercises optional UI controls through real Live updates without persistence.</summary>
public class UiAdvancedForm : LiveComponent
{
    public string Date { get; set; } = "2026-06-15";
    public List<string> Tags { get; set; } = ["design"];
    public string Content { get; set; } = "hello";
    public int Saves { get; set; }
    public void Save() => Saves++;
}
