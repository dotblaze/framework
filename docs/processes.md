# Processes

- [Introduction](#introduction)
- [Invoking Processes](#invoking-processes)
    - [Process Options](#process-options)
    - [Process Output](#process-output)
- [Asynchronous Processes](#asynchronous-processes)
- [Testing](#testing)

<a name="introduction"></a>

## Introduction

The `Process` facade runs external programs, like Laravel's: build tools, `git`, image converters, backups.

```csharp
var result = await Process.Run("git log --oneline -5");

result.Successful();   // exit code 0
result.Failed();
result.ExitCode;
result.Output();       // standard output
result.ErrorOutput();  // standard error
```

<a name="invoking-processes"></a>

## Invoking Processes

A string runs through the shell (`/bin/sh -c`, or `cmd /c` on Windows), so pipes and `&&` work. To pass arguments without a shell (no quoting problems with user input), give the program and the arguments separately:

```csharp
await Process.Run("ls -la | grep .cs");
await Process.Run("convert", [upload, "-resize", "200x200", thumbnail]);
```

`Throw()` turns a non-zero exit code into a `ProcessFailedException` (with the error output):

```csharp
var output = (await Process.Run("npm run build")).Throw().Output();
```

<a name="process-options"></a>

### Process Options

```csharp
await Process.Path("/var/www/app")      // working directory
    .Timeout(120)                        // seconds; default 60, Forever() for none
    .Env(new { NODE_ENV = "production" })
    .Input("data for stdin")
    .Run("npm run build");
```

A process that runs past its timeout is killed (with its child processes) and a `ProcessTimedOutException` is thrown. Inside a [queued job](queues.md#timeouts), the job's own timeout stops the process too.

<a name="process-output"></a>

### Process Output

Read output while it is produced by passing a callback; the type is `"out"` or `"err"`:

```csharp
await Process.Run("npm run build", (type, line) => Log.Info("{Type}: {Line}", type, line));
```

<a name="asynchronous-processes"></a>

## Asynchronous Processes

`Start` does not wait for the process:

```csharp
var process = Process.Start("php artisan queue:work");
// ... other work
if (process.Running()) process.Kill();
var result = await process.Wait();
```

<a name="testing"></a>

## Testing

`Process.Fake()` records commands instead of running them. Map command patterns (`*` is a wildcard) to results; other commands succeed with no output:

```csharp
var processes = Process.Fake(new()
{
    ["git log*"] = Process.Result("abc123 first commit"),
    ["npm *"] = Process.Result(errorOutput: "boom", exitCode: 1),
});

await deployer.Deploy();

processes.AssertRan("git pull");
processes.AssertRan(p => p.Command == "npm run build" && p.Directory == "/var/www/app");
processes.AssertNotRan("rm -rf /");
processes.AssertRanTimes("git pull", 1);
```
