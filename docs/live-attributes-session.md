# Session-Backed Properties

**DotBlaze has no `[Session]` property attribute.** Live state normally lives in the signed browser snapshot. Persist selected values explicitly with the ordinary asynchronous `Session` facade when they should survive a page reload.

- [Persist a Preference](#persist-a-preference)
- [Choose When to Save](#choose-when-to-save)
- [Behavior and Limits](#behavior-and-limits)
- [Related Documentation](#related-documentation)

<a name="persist-a-preference"></a>
## Persist a Preference

```csharp
public class RememberedSearch : LiveComponent<RememberedSearch>
{
    public string Search { get; set; } = "";

    public override async Task Mount() =>
        Search = await Session.Get<string>("post-search.term") ?? "";

    public override void Rules(RuleSet<RememberedSearch> r) =>
        r.Field(x => x.Search).MaximumLength(200);

    public async Task Apply()
    {
        await Validate();
        await Session.Put("post-search.term", Search);
    }

    public async Task Clear()
    {
        Search = "";
        ResetErrors();
        await Session.Forget("post-search.term");
    }
}
```

```html
@model RememberedSearch
<form live:submit="Apply">
    <input type="search" live:model="Search" />
    <p>{{ Model.Error("Search") }}</p>
    <button type="submit">Remember search</button>
    <button type="button" live:click="Clear">Clear</button>
</form>
```

<a name="choose-when-to-save"></a>
## Choose When to Save

`Mount()` restores the preference on a new component mount. Later requests restore the current snapshot instead; they do not automatically reread the session. Saving only in `Apply()` makes persistence explicit and allows validation first.

An `UpdatedSearch()` hook could validate and save after each browser update, but plain deferred `live:model` does not send every keystroke. Direct C# assignments do not invoke browser-update hooks; persist those changes explicitly if needed.

<a name="behavior-and-limits"></a>
## Behavior and Limits

Session values are per visitor/session, not per component instance. Two tabs or components using the same key can overwrite one another. Choose application-specific keys, keep values small, and use account-scoped durable storage for cross-device preferences.

Restoring a value into a public property makes it visible in the browser snapshot. Do not put credentials or sensitive server-only session values there. Session persistence does not validate or authorize input. Cookie-backed session changes must happen before a streaming action flushes its first chunk; response headers cannot be changed afterward.

<a name="related-documentation"></a>
## Related Documentation

[Properties](live.md#properties) · [Lifecycle hooks](live.md#lifecycle-hooks) · [Validation](live.md#forms-and-validation) · [Flash data](live.md#redirecting) · [Sessions](session.md)
