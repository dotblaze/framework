# Roadmap

- [Planned](#planned)
    - [Facades](#facades)
    - [Helpers](#helpers)
- [Known Gaps](#known-gaps)

<a name="planned"></a>

## Planned

- [ ] **A license.** The packages on nuget.org do not declare one yet; see [Releasing](contributions.md#releasing).
- [ ] **Declaring the API stable (`1.0`).** Use DotBlaze in internal projects first, then freeze the public API.

Suggested implementation order: expand `Str` and `Arr`, introduce a testable clock, add `Validator` and `Cookie`, then work through the remaining helpers and facades.

The checklists below describe planned public APIs. Complete each item with focused tests and updates to the relevant documentation, including the [facade reference](facades.md#facade-reference) or [helpers reference](helpers.md).

Build on the existing MVC request, response, redirect, and view APIs, `System.IO`, `Task.WhenAll`, and LINQ wherever they already provide the required behavior.

<a name="facades"></a>

### Facades

- [ ] **Date / clock.** Provide a shared clock based on .NET's `TimeProvider`, with controllable time for tests. Route framework clock reads through it so freezing time also affects framework behavior.
- [ ] **Validator.** Provide a facade for standalone validation, reusing `RuleSet<T>` and FluentValidation. `FormRequest<T>` already handles request validation.
- [ ] **Cookie.** Provide a centralized API to read, create, delete, and queue response cookies, building on ASP.NET Core's cookie APIs.
- [ ] **Context.** Store scoped metadata such as request IDs and user IDs, include it in logs, and propagate it to queued jobs.
- [ ] **Pipeline.** Provide a general-purpose API for passing data through a sequence of application handlers.
- [ ] **Artisan / console.** Expose in-process command execution to controllers and services, reusing the command runner behind `Command.Call()`.
- [ ] **Image.** Support resizing, cropping, format conversion, and image optimization alongside existing upload and storage support.
- [ ] **Vite.** Integrate the development server and production asset manifest. The sample currently builds assets with Tailwind CLI.

<a name="helpers"></a>

### Helpers

- **Strings (`Str` and fluent `Stringable`)**
    - [ ] Case conversion: `Snake`, `Camel`, `Studly`, `Kebab`, and `Headline`.
    - [ ] Substring extraction: `Before`, `After`, and `Between`.
    - [ ] Text utilities: `Words` and `Mask`.
    - [ ] Inflection: public `Plural` and `Singular` helpers.
    - Reuse the internal `Naming` implementation where applicable; its existing pluralization rules are limited to simple English words without irregular forms.
- **Arrays (`Arr`)**
    - [ ] Key checks: `Has` and `HasAny`.
    - [ ] Key filtering and removal: `Except`, `Forget`, and `Pull`.
    - [ ] Data extraction: `Flatten` and `Pluck`.
- **Numbers (`Number`)**
    - [ ] Currency and percentage formatting.
    - [ ] Human-readable file sizes and abbreviated numbers such as `1.2K`.
- **Nested data**
    - [ ] Equivalents of `data_get`, `data_set`, and `data_forget` for objects and collections, including wildcard paths. Existing `Arr.Get` and `Arr.Set` handle nested dictionaries without wildcards.
- **General utilities**
    - [ ] `Retry` for general callbacks; HTTP and queue retries already have dedicated implementations.
    - [ ] `Tap` to perform an action on a value and return that value.
    - [ ] `Once` to evaluate a callback once within a defined lifetime and reuse its result.
    - [ ] `Blank` and `Filled` for consistent empty-value checks.
- **Application paths**
    - [ ] `BasePath`, `AppPath`, `StoragePath`, `PublicPath`, and `ResourcePath`, using the application's configured roots.

<a name="known-gaps"></a>

## Known Gaps

These Laravel features are not built and are not planned yet:

- Inertia starter kits (React or Vue). DotBlaze's front end is Blade or Razor views, Tailwind, and Alpine, with [live components](live.md).
- First-party packages like Scout (full-text search) and Cashier (billing).
- Interactive prompts (`ask`, `confirm`), tables, and progress bars in console commands.
