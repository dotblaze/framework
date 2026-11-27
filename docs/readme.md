# DotBlaze Documentation

Start with [Installation](installation.md). The full table of contents is in [documentation.md](documentation.md).

## Contribution Guidelines

- One topic per file. The file name is the page slug (`routing.md` → `/docs/{version}/routing`).
- Every page starts with a `# Title`, followed by a bullet list linking to its sections. Each `##`/`###` heading is preceded by `<a name="slug"></a>` so links stay stable when a heading changes.
- Link to other pages with relative links, e.g. `[queues](queues.md#dispatching-jobs)`.
- Use `dotblaze <command>` in application command examples and `dotblaze serve` to start the app. Explain direct `dotnet run -- ...` usage as a CLI fallback; published applications use `dotnet App.dll ...`.
- Document only what the code does today. Features that are not built yet go in a short "Not Yet Available" note; larger gaps are listed on the roadmap (`roadmap.md#known-gaps`).
- Code samples must compile against the current API. Prefer examples from `samples/SampleApp`.
