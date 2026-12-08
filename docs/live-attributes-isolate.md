# Request Isolation

**There is no `[Isolate]` attribute or general public switch to disable request bundling.** DotBlaze automatically batches independent component commits made in the same browser turn. Components containing a `live:stream` target use separate update requests so they can receive incremental output.

- [Normal Request Scheduling](#normal-request-scheduling)
- [Streaming a Long Action](#streaming-a-long-action)
- [Limits](#limits)
- [Related Documentation](#related-documentation)

<a name="normal-request-scheduling"></a>
## Normal Request Scheduling

Each component serializes its own requests. Independent components queued together are grouped into batches of up to 50, sent to `/_live/batch`; a single entry uses `/_live/update`. The server processes batch entries sequentially, verifies each snapshot and route checks independently, and returns per-entry statuses.

A slow batch entry can delay the other entries' responses. Splitting UI into child components isolates their state and DOM ownership, **not necessarily their HTTP transport**. Lazy components have no special isolation option.

<a name="streaming-a-long-action"></a>
## Streaming a Long Action

When incremental progress is genuinely needed, use the supported streaming API:

```csharp
public async Task CountPosts()
{
    await Gate.Authorize("view-post-count"); // Application-defined ability.
    await Stream("progress", "Counting…\n", replace: true);
    var count = await Post.Query().Count();
    await Stream("progress", $"Found {count} posts.\n");
}
```

```html
<div>
    <button type="button" live:click="CountPosts">Count posts</button>
    <pre live:stream="progress" aria-live="polite"></pre>
</div>
```

The client detects the owned streaming target and sends this component separately. Do not add meaningless stream elements as an undocumented isolation flag. For independent durable jobs, use the application's queue infrastructure and a persisted status view instead.

<a name="limits"></a>
## Limits

Separate requests are not a security boundary, transaction boundary, background worker, or lock. Concurrent tabs and other clients can still act on the same records. Use database transactions and concurrency controls for shared writes. Streaming keeps its HTTP request open, and intermediaries can buffer chunks. A batch can partially succeed; do not treat it as all-or-nothing.

<a name="related-documentation"></a>
## Related Documentation

[How requests work](live.md#how-it-works) · [Streaming](live.md#streaming) · [Nested components](live.md#nesting-components)
