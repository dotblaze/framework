# Context

- [Scoped Metadata](#scoped-metadata)
- [Logs, Commands, and Jobs](#logs-commands-and-jobs)

<a name="scoped-metadata"></a>

## Scoped Metadata

Use `Context` to attach JSON-serializable metadata to the current service scope:

```csharp
Context.Add("request_id", HttpContext.TraceIdentifier);
Context.Add("user_id", user.Id);
var requestId = Context.Get<string>("request_id");
var hasUser = Context.Has("user_id");
Context.Forget("user_id");
```

`Context.All()` returns a snapshot of the metadata as JSON elements. `Context.Flush()` clears the scope. Each HTTP request and background service scope has its own repository; parallel requests do not share metadata. Values are serialized when added, so later mutations to the original object do not change the stored value.

<a name="logs-commands-and-jobs"></a>

## Logs, Commands, and Jobs

Service scopes expose the metadata through .NET logging scopes. Enable scope output in your logger to include it in log output. `Log.Fake()` records the metadata in each `LogEntry.Context`.

Queued jobs capture a snapshot at dispatch, including after-commit dispatch, chains, and batch callbacks. Workers restore it for processing and failure handling, then discard it. This applies to both sync and persisted queues. Jobs created before this feature run with empty context.

`Artisan.Call()` and `Command.Call()` copy the caller's context into their own command scope. Changes made by a nested command or sync queued job do not modify the caller's context.

Only put metadata appropriate for logs and queue payloads here; both persist the supplied values.
