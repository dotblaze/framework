# Bundled SVG sources

SVG files are copied unchanged from these pinned revisions. No downloads occur during build or runtime.

| Prefix | Repository | Commit | Directory | Files |
| --- | --- | --- | --- | ---: |
| `heroicon-` | https://github.com/driesvints/blade-heroicons | `6310d4d3e44c783ebfdddc2de39a5f7d57df45d0` | `resources/svg` | 1288 |
| `lucide-` | https://github.com/mallardduck/blade-lucide-icons | `3033fd65827590ad4fbaa1bb6060eda0ee273630` | `resources/svg/icons` (not lab) | 2449 |
| `feather-` | https://github.com/brunocfalcao/blade-feather-icons | `feec0b6bb4a4b57c0ec7f4614ab20573d4b8b338` | `resources/svg` | 286 |

The `licenses` directory contains both the Blade wrapper notices and original artwork notices. All six notices ship in the NuGet package.

Original artwork license sources:

- Heroicons: https://github.com/tailwindlabs/heroicons/blob/616b7a4dbbf3d011760af8066262cd5c6b3868f3/LICENSE (MIT).
- Lucide: https://github.com/lucide-icons/lucide/blob/44bfe3f3ba0ec3667e1d282aa639e9f1c9bfb975/LICENSE (ISC and MIT for Feather-derived icons).
- Feather: https://github.com/feathericons/feather/blob/3dc050d97405062eba78aa57115c0a15c63abdaa/LICENSE (MIT).

When updating, pin new revisions, retain their notices, copy only the directories above, and run the icon catalog tests before packing. SVGs are trusted bundled assets, not arbitrary user uploads: tests reject scripts, external references, styles, entities, and unexpected markup.
