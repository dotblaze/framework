# Boost

- [Introduction](#introduction)
- [Complete Example: Set Up an Agent](#complete-example)
- [Installation](#installation)
    - [Keeping Up to Date](#keeping-up-to-date)
- [MCP Server](#mcp-server)
    - [Tools](#tools)
    - [Logs](#logs)
- [Guidelines](#guidelines)
- [Skills](#skills)
- [Project Rules](#project-rules)
- [Texts for Your Package](#texts-for-your-package)
- [Security](#security)

<a name="introduction"></a>

## Introduction

`DotBlaze.Boost` helps coding agents, such as Claude Code, Codex, and Cursor, to write correct DotBlaze code. It gives them an [MCP](mcp.md) server that knows your application and this documentation, guidelines they always read, and skills they read when a task needs them.

It only works in the `Development` environment (`APP_ENV=local`).

<a name="installation"></a>

## Installation

```shell
dotnet add package DotBlaze.Boost
dotnet build
dotblaze boost:install --agents=claude_code,codex
```

| Agent | Guidelines | Skills | MCP configuration |
|---|---|---|---|
| `claude_code` | `CLAUDE.md` | `.claude/skills` | `.mcp.json` |
| `codex` | `AGENTS.md` | `.agents/skills` | `.codex/config.toml` |
| `cursor` | `AGENTS.md` | `.cursor/skills` | `.cursor/mcp.json` |
| `copilot` | `AGENTS.md` | `.github/skills` | `.vscode/mcp.json` |
| `gemini` | `GEMINI.md` | `.gemini/skills` | `.gemini/settings.json` |

Without `--agents`, the command uses the agents whose files your project already has. `--no-guidelines`, `--no-skills`, and `--no-mcp` leave a part out. Your choice is saved in `boost.json`.

Existing files keep their content: the guidelines are written between two `<dotblaze-boost-guidelines>` tags, and only the server `dotblaze-boost` is added to an MCP configuration. A JSON file with comments is refused, because they would be lost.

The agent may ask you to approve the server before it uses it.

<a name="keeping-up-to-date"></a>

### Keeping Up to Date

After you update or add packages, build the application and run:

```shell
dotblaze boost:update
```

<a name="mcp-server"></a>

## MCP Server

Agents start the server with `dotnet run --no-build --no-launch-profile -- mcp:start dotblaze-boost`, in the application's folder. It runs the application as it was last built: build before you start the agent, and restart the server to see new models or routes.

<a name="tools"></a>

### Tools

| Tool | Returns |
|---|---|
| `application-info` | Versions, installed packages, database, and models. |
| `list-routes` | Routes, with an optional filter. |
| `get-absolute-url` | The full URL of a path or named route. |
| `database-connections` | The configured connections. |
| `database-schema` | Tables; with a filter also columns, indexes, and foreign keys. |
| `database-query` | The rows of one read-only query. |
| `last-error`, `read-log-entries` | Errors and log entries of the application. |
| `browser-logs` | Console messages and JavaScript errors of the browser. |
| `search-docs` | Sections of this documentation. It is inside the package, so it matches the installed version and works offline. |
| `record-rule` | Saves a [project rule](#project-rules). |

<a name="logs"></a>

### Logs

DotBlaze itself does not write [log files](logging.md#log-providers), so Boost records entries in `storage/logs/app.jsonl` while you develop. For the browser it adds a small script to HTML pages, which sends what the console shows to `storage/logs/browser.jsonl`. A file moves to `.1` at 5 MB. Log levels are those of your logging configuration.

<a name="guidelines"></a>

## Guidelines

Guidelines are short texts that an agent always has in view. Boost has them for the framework and for the Panel if it is installed. Add your own as Markdown files in `.ai/guidelines` and run `boost:update`. A file with the same name as one of Boost's, such as `core.md`, replaces it.

<a name="skills"></a>

## Skills

A skill explains one kind of work and is only read for it:

| Skill | Installed with |
|---|---|
| `live-development` | Always |
| `mcp-development` | Always |
| `infer-conventions` | Always |
| `panel-development` | DotBlaze.Panel |
| `dusk-testing` | DotBlaze.Dusk, also in a test project beside the application |

Put your own in `.ai/skills/{name}/SKILL.md`, with the `name` and `description` that the [Agent Skills format](https://agentskills.io) requires, and run `boost:update`. A folder with the name of a Boost skill replaces that skill.

<a name="project-rules"></a>

## Project Rules

Rules record what is special about **your** application. Ask your agent, for example: "Remember that we store money in integer cents." It calls `record-rule`, which writes to `.ai/rules`:

```markdown
---
paths:
  - "app/Models/**"
---

# Rules for app/Models/**

## Money in cents

Store money as integer cents, never as a floating point number.
```

`.ai/rules/index.md` lists which files each rule is for, and agents read only those that match. Commit the folder. To start from existing code, ask the agent to use the `infer-conventions` skill. Rules you edit by hand appear in the index after `boost:update`.

Set `boost__rules=false` in the environment to turn rules off.

<a name="texts-for-your-package"></a>

## Texts for Your Package

A [package](packages.md) can bring its own guidelines and skills as embedded resources. `boost:install` finds them in every installed package:

```xml
<ItemGroup>
    <EmbeddedResource Include="boost/guidelines/courier.md" LogicalName="boost/guidelines/courier.md" />
    <EmbeddedResource Include="boost/skills/courier-development/SKILL.md" LogicalName="boost/skills/courier-development/SKILL.md" />
</ItemGroup>
```

<a name="security"></a>

## Security

The tools give an agent, and the company that runs its model, access to the data in your development database and logs. Do not connect Boost to production data.

`database-query` accepts one statement that starts with `SELECT`, `WITH`, `EXPLAIN`, `SHOW`, or `DESCRIBE`, and always rolls back. SQLite, PostgreSQL, MySQL, and Oracle are also told to refuse writes. SQL Server has no such setting, so there only the rollback protects you.

Settings, as environment variables: `boost__enabled=false` turns everything off, `boost__browser_logs=false` only the script in pages.

<a name="complete-example"></a>

## Complete Example: Set Up an Agent

In the [Blog application](examples.md):

```shell
dotnet add package DotBlaze.Boost
dotnet build
dotblaze migrate
dotblaze boost:install --agents=claude_code
dotblaze serve
```

Start the agent in the same folder and ask: "Which columns does the posts table have, and what was the last error?" It should call `database-schema` and `last-error`. If the server does not start, run `dotnet run --no-build --no-launch-profile -- mcp:start dotblaze-boost` yourself: it must wait for input without printing anything on standard output.
