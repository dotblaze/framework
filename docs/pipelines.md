# Pipelines

- [Building a Pipeline](#building-a-pipeline)
- [Injected Handlers](#injected-handlers)

<a name="building-a-pipeline"></a>

## Building a Pipeline

`Pipeline.Send(value)` creates a typed asynchronous pipeline. Handlers execute in registration order and may transform the value, wrap later handlers, or return without calling `next`:

```csharp
var result = await Pipeline.Send("  hello  ")
    .Through(
        (value, next) => next(value.Trim()),
        (value, next) => next(value.ToUpperInvariant()))
    .ThenReturn(); // "HELLO"
```

Use `.Then(value => SomeAsyncOperation(value))` for a final callback returning the same value type. An empty pipeline passes the original value to the final callback. Exceptions and cancellation from handlers propagate to the caller.

<a name="injected-handlers"></a>

## Injected Handlers

Implement `IPipe<T>` for a reusable handler:

```csharp
public class NormalizeTitle : IPipe<string>
{
    public Task<string> Handle(string value, Func<string, Task<string>> next) =>
        next(value.Trim());
}

var title = await Pipeline.Send("  New post ").Through<NormalizeTitle>().ThenReturn();
```

Class handlers are resolved or constructed through the active service scope, so constructors can accept dependencies. Delegate-only pipelines work without a service scope.
