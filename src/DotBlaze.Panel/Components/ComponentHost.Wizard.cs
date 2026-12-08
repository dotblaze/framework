using DotBlaze.Schemas.Components;

namespace DotBlaze.Components;

public sealed partial class ComponentHost
{
    async Task ValidateWizard(string form, string wizard, int step)
    {
        var definition = Forms.GetValueOrDefault(form) ?? throw new AuthorizationException();
        AssembleItems(FormPath(form), definition.Schema.Items, State.Forms[form]);
        var values = State.Forms[form];
        var target = definition.Schema.Visible(values).OfType<Wizard>().SingleOrDefault(w => w.WizardId == wizard) ?? throw new AuthorizationException();
        var steps = target.StepList.Where(s => s.IsVisible(values)).ToArray();
        if (step < 0 || step >= steps.Length) throw new LiveException("Invalid wizard step.");
        await Validate(DotBlaze.Schemas.Schema.Make().Components(steps[step].Children.ToArray()), values, FormPath(form));
        Owner.State.Dispatches.Add(new("panel-wizard-step", new { wizard, step = Math.Min(step + 1, steps.Length - 1), component = Owner.Id, form = FormPath(form) }, "@" + Owner.Id));
    }
}
