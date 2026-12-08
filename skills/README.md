# DotBlaze Agent Skill

Guidance for AI coding agents building, debugging, and testing DotBlaze applications. This skill follows DotBlaze's C# APIs rather than copying PHP syntax from Laravel, Livewire, or Filament.

## Contents

- [`dotblaze/SKILL.md`](dotblaze/SKILL.md): workflow, documentation map, application conventions, CLI, CRUD, security, Blade, Live Components, Panel, and testing.

The skill is written in English for use across projects; agents are instructed to respond in the user's language. Its references cover DotBlaze 1.x (.NET 10); agents must match APIs to the application's installed package version.

## Installation with the Skills CLI

Requires Node.js 22.20 or later and npm. Use the [`skills` CLI](https://github.com/vercel-labs/skills), spelled **`skills`**, not `skill`.

Run this from the application project where you want to use the skill:

```sh
npx skills add https://github.com/dotblaze/framework/tree/1.x/skills/dotblaze
```

Follow the prompts to choose your AI agent and installation scope. The URL explicitly selects the `1.x` branch instead of relying on the repository's default branch. **The GitHub commands require this skill folder to have been pushed to that branch.** For an unpublished checkout, use the local installation below.

### Choose an agent

Use `-a` to select an agent directly. Run only the command for the agent you use:

```sh
# Claude Code
npx skills add https://github.com/dotblaze/framework/tree/1.x/skills/dotblaze -a claude-code

# Codex
npx skills add https://github.com/dotblaze/framework/tree/1.x/skills/dotblaze -a codex

# Cursor
npx skills add https://github.com/dotblaze/framework/tree/1.x/skills/dotblaze -a cursor

# GitHub Copilot
npx skills add https://github.com/dotblaze/framework/tree/1.x/skills/dotblaze -a github-copilot

# Gemini CLI
npx skills add https://github.com/dotblaze/framework/tree/1.x/skills/dotblaze -a gemini-cli
```

Repeat `-a` to target multiple agents in one command. See the CLI's [supported agents](https://github.com/vercel-labs/skills/blob/main/docs/agents.md) for other identifiers.

### Install globally

Installation is project-scoped by default. Add `-g` to make the skill available across projects for your user:

```sh
npx skills add https://github.com/dotblaze/framework/tree/1.x/skills/dotblaze -a claude-code -g
```

### Install from a local checkout

From your application project, pass the path to this repository's skill folder. Replace the example path with your checkout location; forward slashes also work in Windows paths:

```sh
npx skills add "/path/to/framework/skills/dotblaze" -a claude-code
```

If you are already in the framework repository root and want to install the skill for that checkout:

```sh
npx skills add ./skills/dotblaze -a claude-code
```

### Inspect before installing

List skills without installing them:

```sh
npx skills add https://github.com/dotblaze/framework/tree/1.x/skills/dotblaze --list
```

The shorter repository command is also supported **when the skill is available on the repository's default branch**:

```sh
npx skills add dotblaze/framework --skill dotblaze
```

Inspect any existing customized `dotblaze` skill before installation: installing another skill with the same name can overwrite it. The CLI manages skill installation separately from DotBlaze's application dependencies. See its [command reference](https://github.com/vercel-labs/skills/blob/main/docs/commands.md) for details.

## Manual installation in Claude Code

Without the Skills CLI, copy the **entire `dotblaze` folder**, not the `skills` folder, to one of these locations:

| Scope | Installed location |
|---|---|
| One application project | `<project>/.claude/skills/dotblaze/SKILL.md` |
| All projects for the current user | `~/.claude/skills/dotblaze/SKILL.md` |

On Windows, `~` refers to the user's profile directory. Inspect any existing customized skill with the same name before overwriting it.

This repository's `skills/` folder is a distribution source, not a directory Claude Code automatically discovers. After copying the skill, start a new session in the application project and confirm that `/dotblaze` is available.

For other agents supporting the Agent Skills format (`SKILL.md` with `name` and `description` frontmatter), copy the same folder to the skill location specified by that agent's documentation. Activation commands depend on the agent.

## Usage

Invoke the skill explicitly, for example:

```text
/dotblaze Build article CRUD with validation, an ownership policy, and HTTP tests.
```

```text
/dotblaze Add search and pagination using the existing Live Component.
```

```text
/dotblaze Create a Panel resource for the Product model with admin-only access.
```

Agents can also select the skill based on its description when users request DotBlaze-related work.

## Documentation and limitations

The skill can be copied without the entire framework repository. Agents prefer local documentation when available; otherwise, the skill points to upstream documentation and requires version matching. Source references: [`docs/README.md`](../docs/README.md), [`docs/examples.md`](../docs/examples.md), and [`samples/SampleApp`](../samples/SampleApp).

This skill does not automatically install SDKs, NuGet packages, the CLI, or MCP servers. It includes no installation scripts, agent configuration changes, or automatic database access. Builds, tests, migrations, and generators must still be run as needed and with the user's authorization.
