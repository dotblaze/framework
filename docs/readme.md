# DotBlaze Documentation

DotBlaze is a Laravel-style web framework on top of ASP.NET Core. This folder holds its documentation, one Markdown file per topic, in the same layout as [laravel/docs](https://github.com/laravel/docs).

Start with [Installation](installation.md). The full table of contents is in [documentation.md](documentation.md).

## Contribution Guidelines

- One topic per file. The file name is the page slug (`routing.md` → `/docs/{version}/routing`).
- Every page starts with a `# Title`, followed by a bullet list linking to its sections. Each `##`/`###` heading is preceded by `<a name="slug"></a>` so links stay stable when a heading changes.
- Link to other pages with relative links, e.g. `[queues](queues.md#dispatching-jobs)`.
- Document only what the code does today. Features that are planned but not built yet go in a short "Not Yet Available" note that names the roadmap phase.
- Code samples must compile against the current API. Prefer examples from `samples/SampleApp`.
