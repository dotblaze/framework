using DotBlaze.Forms.Components;
using DotBlaze.Schemas.Components;

namespace DotBlaze.Panel.Live;

public sealed partial class ResourcePageComponent
{
    /// <summary>The browser event the wizard listens to: the step it may show next.</summary>
    public const string WizardStepEvent = "panel-wizard-step";

    /// <summary>
    /// Validates the fields of one wizard step (only the visible, enabled fields of that step) and, when they are valid,
    /// tells the browser to show the next step. Errors are shown on the fields like on save.
    /// </summary>
    public async Task ValidateWizardStep(string wizard, int step)
    {
        var resource = await FormResource();
        var values = Values();
        var target = resource.FormSchema.Visible(values).OfType<Wizard>().FirstOrDefault(w => w.WizardId == wizard) ?? throw new AuthorizationException();
        var steps = target.StepList.Where(s => s.IsVisible(values)).ToList();
        if (step < 0 || step >= steps.Count) throw new LiveException("Invalid wizard step.");
        var fields = Schemas.Schema.Make().Components(steps[step].Children.ToArray()).Visible(values).OfType<Field>().Where(f => !f.IsDisabled).ToList();
        if (fields.Count > 0) ResetErrors(fields.Select(f => "Data." + f.Name).ToArray());
        var valid = true;
        foreach (var field in fields)
        {
            if (field is FileUpload && (Uploads.GetValueOrDefault(field.Name) is not null || MultipleUploads.GetValueOrDefault(field.Name) is { Count: > 0 })) continue;
            if (field.Validate(values.GetValueOrDefault(field.Name, ""), values) is { } error) { AddError("Data." + field.Name, error); valid = false; }
        }
        if (valid) Dispatch(WizardStepEvent, new { wizard, step = Math.Min(step + 1, steps.Count - 1) });
    }
}
