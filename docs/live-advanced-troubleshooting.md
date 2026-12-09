# Troubleshooting

Find the failed layer first: initial HTML, JavaScript boot, network request, server validation, or DOM morph. Do not remove security checks to make a failing update pass.

- [Observe the failure](#observe-the-failure)
- [Symptoms and checks](#symptoms-and-checks)
- [Confirm with a test](#confirm-with-a-test)

<a name="observe-the-failure"></a>

## Observe the failure

```javascript
window.addEventListener("live:error", event => {
    console.warn("Live update failed", event.detail.status);
});
window.addEventListener("live:upload-error", event => {
    console.warn("Upload failed", event.detail.message);
});
```

Install these listeners once from the page’s script, not from a repeated component render. Avoid logging snapshots or response bodies containing user data. Use the Network panel and server logs for the specific request.

<a name="symptoms-and-checks"></a>

## Symptoms and checks

| Symptom | Check |
|---|---|
| Click does nothing | Load one `Live.Scripts()` variant, use `live:click`, inspect console errors and component root attributes. |
| Alpine starts twice | Remove the separately loaded Alpine runtime; Live already includes it. |
| `419` update | Session/CSRF changed; reload the page. Do not exempt the endpoint from CSRF. |
| `403` update | Check authorization, persistent middleware, locked writes, and snapshot/Data Protection keys. |
| `404` update with `expired` | The page's path no longer resolves to the route the component was rendered on, usually after a deploy changed routes. Reloading the page fixes it. |
| `404` during hydration | The component identity or referenced model may no longer exist. |
| Field validation error | Inspect `Model.Errors`, type conversion, initialized nested objects, and server rules. |
| Child shows the wrong record | Check stable unique component keys, not loop positions. |
| Widget loses state | Put third-party-owned DOM inside `live:ignore` and initialize idempotently. |
| A lazy component never appears | Check nonzero placeholder size, viewport visibility, and the update request. |
| Streaming arrives all at once | Check proxy buffering and whether a true incremental request is used. |

<a name="confirm-with-a-test"></a>

## Confirm with a test

`DotBlaze.Testing` drives a component over HTTP the way live.js does, like Livewire's `Livewire::test`: it reads the component's snapshot from a page, sends updates and calls to `/_live/update`, and checks the returned state, HTML, errors, and effects:

```csharp
var counter = await app.Client().Live("/", "counter");
await counter.Call("Increment");
counter.AssertSet("Count", 1).AssertSee("1");

var form = await app.Client().ActingAs(user).Live("/posts/create", "post-form");
await form.Set(new { Title = "" });
form.AssertHasErrors("Title");
```

See [Testing Live Components](http-tests.md#testing-live-components) for every method. `tests/Browser/live.dom.js` checks DOM morphing; `live.features.js` checks browser behavior against deterministic HTTP fixtures. `live.directives.js` covers the directive reference, scoped CSS boundaries, Teleport/Alpine lifecycle, pointer/keyboard sorting, downloads, and streaming success/error/cancellation. `live.e2e.js` drives the running sample end to end. `live.server-features.e2e.js` exercises computed caching/invalidation, scoped styles, directives, Teleport, real downloads, and incremental streaming against the real `/_live` endpoints (no HTTP mocks). All five run with `npm test` in `tests/Browser` (job `browser` in CI). The sample must run in `Testing` (`APP_ENV=Testing`); the feature fixture at `/_testing/live-features` is not routed in other environments. Use a separate test database/storage, `mail.default=log`, `queue.default=sync`, and pass `BASE_URL` and `SERVER_LOG` to the browser tests. Optional `E2E_SCREENSHOT` saves the feature page screenshot. The server-side `LiveComputedStylesTest` and `LiveEffectsTest` cover computed invalidation/isolation, styles, download validation, signed snapshots, incremental output, and stream failures.

[Live overview and installation](live.md#installation) · [Security](live.md#action-security)
