using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace DotBlaze;

/// <summary>
/// Run external programs, like Laravel's <c>Process</c> facade.
/// <code>
/// var result = await Process.Run("git log --oneline -5");
/// if (result.Successful()) Console.WriteLine(result.Output());
///
/// await Process.Path(repo).Timeout(120).Env(new { CI = "1" }).Run("npm run build");
/// </code>
/// A string command runs through the shell (<c>/bin/sh -c</c>, or <c>cmd /c</c> on Windows); pass the program and its
/// arguments separately to run it without a shell.
/// </summary>
public static class Process
{
    public static PendingProcess Path(string directory) => new PendingProcess().Path(directory);
    public static PendingProcess Timeout(int seconds) => new PendingProcess().Timeout(seconds);
    public static PendingProcess Env(object variables) => new PendingProcess().Env(variables);
    public static PendingProcess Input(string input) => new PendingProcess().Input(input);
    public static PendingProcess Forever() => new PendingProcess().Forever();

    public static Task<ProcessResult> Run(string command, Action<string, string>? output = null) => new PendingProcess().Run(command, output);
    public static Task<ProcessResult> Run(string program, IEnumerable<string> arguments, Action<string, string>? output = null) => new PendingProcess().Run(program, arguments, output);

    /// <summary>Start without waiting; <see cref="InvokedProcess.Wait"/> for the result.</summary>
    public static InvokedProcess Start(string command, Action<string, string>? output = null) => new PendingProcess().Start(command, output);

    /// <summary>Record commands instead of running them; patterns (with <c>*</c>) map commands to results.</summary>
    public static ProcessFake Fake(Dictionary<string, ProcessResult>? results = null)
    {
        var fake = new ProcessFake(results ?? []);
        Facade.Swap<IProcessRunner>(fake);
        return fake;
    }

    /// <summary>A result for <see cref="Fake"/>.</summary>
    public static ProcessResult Result(string output = "", string errorOutput = "", int exitCode = 0) => new("", exitCode, output, errorOutput);
}

/// <summary>Runs processes; swapped by <see cref="Process.Fake"/>.</summary>
public interface IProcessRunner
{
    Task<ProcessResult> Run(ProcessStart start, Action<string, string>? output, CancellationToken cancellation);
}

/// <summary>What to run and how.</summary>
public sealed record ProcessStart(string Command, string FileName, IReadOnlyList<string> Arguments, string? Directory, IReadOnlyDictionary<string, string?> Environment, string? Input, TimeSpan? Timeout);

public sealed class PendingProcess
{
    string? directory, input;
    TimeSpan? timeout = TimeSpan.FromSeconds(60);
    readonly Dictionary<string, string?> environment = [];

    /// <summary>The working directory.</summary>
    public PendingProcess Path(string value) { directory = value; return this; }
    /// <summary>Kill the process and throw <see cref="ProcessTimedOutException"/> after this many seconds (default 60).</summary>
    public PendingProcess Timeout(int seconds) { timeout = TimeSpan.FromSeconds(seconds); return this; }
    public PendingProcess Forever() { timeout = null; return this; }
    /// <summary>Environment variables to add (null removes one).</summary>
    public PendingProcess Env(object variables)
    {
        foreach (var (key, value) in Support.Naming.ToDictionary(variables)) environment[key] = value?.ToString();
        return this;
    }
    /// <summary>Text written to the process's standard input.</summary>
    public PendingProcess Input(string value) { input = value; return this; }

    public Task<ProcessResult> Run(string command, Action<string, string>? output = null) =>
        Facade.Resolve<IProcessRunner>().Run(Shell(command), output, default);

    public Task<ProcessResult> Run(string program, IEnumerable<string> arguments, Action<string, string>? output = null)
    {
        var args = arguments.ToList();
        return Facade.Resolve<IProcessRunner>().Run(
            new ProcessStart(string.Join(" ", [program, .. args]), program, args, directory, environment, input, timeout), output, default);
    }

    public InvokedProcess Start(string command, Action<string, string>? output = null)
    {
        var cancellation = new CancellationTokenSource();
        var task = Facade.Resolve<IProcessRunner>().Run(Shell(command), output, cancellation.Token);
        return new InvokedProcess(task, cancellation);
    }

    ProcessStart Shell(string command) => OperatingSystem.IsWindows()
        ? new(command, "cmd.exe", ["/c", command], directory, environment, input, timeout)
        : new(command, "/bin/sh", ["-c", command], directory, environment, input, timeout);
}

/// <summary>A running process started with <see cref="Process.Start"/>.</summary>
public sealed class InvokedProcess(Task<ProcessResult> task, CancellationTokenSource cancellation)
{
    public bool Running() => !task.IsCompleted;
    public Task<ProcessResult> Wait() => task;
    /// <summary>Stop the process (and its children).</summary>
    public void Kill() => cancellation.Cancel();
}

public sealed record ProcessResult(string Command, int ExitCode, string StandardOutput, string StandardError)
{
    public string Output() => StandardOutput;
    public string ErrorOutput() => StandardError;
    public bool Successful() => ExitCode == 0;
    public bool Failed() => ExitCode != 0;
    public bool SeeInOutput(string text) => StandardOutput.Contains(text, StringComparison.Ordinal);
    public bool SeeInErrorOutput(string text) => StandardError.Contains(text, StringComparison.Ordinal);

    /// <summary>Throw a <see cref="ProcessFailedException"/> when the exit code is not 0; otherwise return the result.</summary>
    public ProcessResult Throw() => Failed() ? throw new ProcessFailedException(this) : this;
}

public sealed class ProcessFailedException(ProcessResult result)
    : Exception($"The command \"{result.Command}\" failed with exit code {result.ExitCode}.{(result.StandardError.Length > 0 ? "\n" + result.StandardError.Trim() : "")}")
{
    public ProcessResult Result => result;
}

public sealed class ProcessTimedOutException(string command, TimeSpan timeout)
    : Exception($"The command \"{command}\" exceeded its timeout of {timeout.TotalSeconds:0.###} seconds.");

internal sealed class ProcessRunner : IProcessRunner
{
    public async Task<ProcessResult> Run(ProcessStart start, Action<string, string>? output, CancellationToken cancellation)
    {
        var info = new ProcessStartInfo(start.FileName)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = start.Input is not null,
            UseShellExecute = false,
            WorkingDirectory = start.Directory ?? "",
        };
        foreach (var argument in start.Arguments) info.ArgumentList.Add(argument);
        foreach (var (key, value) in start.Environment)
            if (value is null) info.Environment.Remove(key); else info.Environment[key] = value;

        using var process = new System.Diagnostics.Process { StartInfo = info };
        var stdout = new StringBuilder();
        var stderr = new StringBuilder();
        process.OutputDataReceived += (_, e) => { if (e.Data is null) return; lock (stdout) stdout.AppendLine(e.Data); output?.Invoke("out", e.Data); };
        process.ErrorDataReceived += (_, e) => { if (e.Data is null) return; lock (stderr) stderr.AppendLine(e.Data); output?.Invoke("err", e.Data); };
        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        if (start.Input is { } input)
        {
            await process.StandardInput.WriteAsync(input);
            process.StandardInput.Close();
        }

        using var timeout = start.Timeout is { } t ? new CancellationTokenSource(t) : new CancellationTokenSource();
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token, cancellation, Job.CurrentCancellation);
        try { await process.WaitForExitAsync(linked.Token); }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
            if (timeout.IsCancellationRequested) throw new ProcessTimedOutException(start.Command, start.Timeout!.Value);
            throw;
        }
        process.WaitForExit();   // flush the output events
        return new ProcessResult(start.Command, process.ExitCode, stdout.ToString(), stderr.ToString());
    }
}

/// <summary>Records commands; answers with the first matching result (or an empty success).</summary>
public sealed class ProcessFake(Dictionary<string, ProcessResult> results) : IProcessRunner
{
    readonly List<ProcessStart> ran = [];
    readonly List<(Regex Pattern, ProcessResult Result)> patterns = results
        .Select(kv => (new Regex("^" + Regex.Escape(kv.Key).Replace(@"\*", ".*") + "$", RegexOptions.Singleline), kv.Value)).ToList();

    public IReadOnlyList<ProcessStart> Ran { get { lock (ran) return [.. ran]; } }

    public Task<ProcessResult> Run(ProcessStart start, Action<string, string>? output, CancellationToken cancellation)
    {
        lock (ran) ran.Add(start);
        var result = patterns.FirstOrDefault(p => p.Pattern.IsMatch(start.Command)).Result ?? Process.Result();
        foreach (var line in result.StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries)) output?.Invoke("out", line);
        return Task.FromResult(result with { Command = start.Command });
    }

    public void AssertRan(string command) => AssertRan(p => p.Command == command, $"\"{command}\" was not run.");
    public void AssertRan(Func<ProcessStart, bool> predicate, string? message = null)
    {
        if (!Ran.Any(predicate)) throw new InvalidOperationException(message ?? "No matching process was run.");
    }
    public void AssertNotRan(string command)
    {
        if (Ran.Any(p => p.Command == command)) throw new InvalidOperationException($"\"{command}\" was run.");
    }
    public void AssertRanTimes(string command, int times)
    {
        var count = Ran.Count(p => p.Command == command);
        if (count != times) throw new InvalidOperationException($"\"{command}\" ran {count} times, not {times}.");
    }
    public void AssertNothingRan()
    {
        if (Ran.Count > 0) throw new InvalidOperationException($"Expected no processes, but {Ran.Count} ran.");
    }
}
