using DotBlaze.Components;
using DotBlaze.Forms.Components;
using Schema = DotBlaze.Schemas.Schema;

namespace SampleApp.LiveComponents;

/// <summary>A second ordinary (non-generic) Live component with independent named form state.</summary>
public class StandaloneNotes : LiveComponent, IHasComponents
{
    public ComponentState Components { get; set; } = new();
    [Locked] public string Status { get; set; } = "";
    void IHasComponents.DefineComponents(ComponentHost host) => host.Form("notes", Schema.Make().Components(
        TextInput.Make("Title").Required().Default("Personal notes"),
        Toggle.Make("Pinned").Default(false),
        Repeater.Make("Items").Schema(TextInput.Make("Text").Required()).Cloneable().Reorderable()));
    public async Task Save()
    {
        var state = await ComponentHost.For(this).GetState("notes");
        Status = "Validated " + state["Title"] + ". This example does not persist notes.";
    }
}
