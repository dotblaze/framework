# live:stream

Display incremental text from a long-running action. Use this directive inside a Live component with `Live.Scripts()` in the page layout. DotBlaze uses `live:`, not `wire:`.

- [Usage and behavior](#usage-and-behavior)

<a name="usage-and-behavior"></a>

## Usage and behavior

A long action can send incremental output before its final render:

```csharp
public async Task RunReport()
{
    await Gate.Authorize("run-reports");
    await Stream("progress", "Starting…\n", replace: true);
    // Perform the work here, awaiting each operation.
    await Stream("progress", "Finished.\n");
}
```

```html
<div>
    <button type="button" live:click="RunReport">Run report</button>
    <pre live:stream="progress" aria-live="polite"></pre>
</div>
```

`await Stream(target, content, replace: false, html: false)` appends **text** by default; `replace: true` clears previous content first. Alternatively, `live:stream.replace="progress"` makes that target replace its content on every chunk. Streamed target contents are preserved through the action's final HTML morph; keep the target present in the returned view. Only opt into `html: true` for trusted, server-authored HTML. Target names are scoped to the current component. Always await each call; do not launch fire-and-forget producers after the action has returned.

Streaming uses the normal authenticated/CSRF-checked update endpoint with an NDJSON response. Snapshot verification and the page's persistent middleware run before the action. The final frame carries the ordinary HTML, signed snapshot, and effects. A failed action sends an error frame without a successful new snapshot; previously displayed chunks cannot be rolled back, and the action is not automatically retried. Once bytes have been flushed, the HTTP status cannot change, so failures are conveyed in that frame. Proxies may buffer responses despite the no-buffer header.

Components with a `live:stream` target are sent independently rather than bundled with other component updates. Non-streaming clients and batch updates receive accumulated frames in `effects.streams` at completion instead of incremental delivery. Streaming is not a background job: the HTTP request must stay open, and application code should honor request cancellation during long work. Complete login/logout, cookie changes, and other response-header operations **before the first chunk**; headers are already committed after it. In particular, cookie-backed session changes cannot be persisted by setting a new cookie after streaming has started.

[Live overview and installation](live.md#installation) · [Security](live.md#action-security)
