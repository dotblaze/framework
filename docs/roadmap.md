# Roadmap

- [Planned](#planned)
- [Known Gaps](#known-gaps)

<a name="planned"></a>

## Planned

- [ ] **A license.** The packages on nuget.org do not declare one yet; see [Releasing](contributions.md#releasing).
- [ ] **Declaring the API stable (`1.0`).** Use DotBlaze in internal projects first, then freeze the public API.

<a name="known-gaps"></a>

## Known Gaps

These Laravel features are not built and are not planned yet:

- Inertia starter kits (React or Vue). DotBlaze's front end is Blade or Razor views, Tailwind, and Alpine, with [live components](live.md).
- First-party packages like Scout (full-text search) and Cashier (billing).
- Interactive prompts (`ask`, `confirm`), tables, and progress bars in console commands.
