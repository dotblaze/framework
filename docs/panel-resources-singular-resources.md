# Singular resources

For a single account profile, enable the panel profile page. For a single custom settings screen, register a custom page. Panel has no dedicated singleton CRUD resource registration.

```csharp
panel.Login().Profile();
```

Open **Profile** from the user menu to edit the signed-in account. For settings owned by a team or another model, implement a [custom page](panel-navigation-custom-pages.md), resolve the owner on the server, and check permission before saving.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/user-menu-dark.png">
  <img src="images/panel/user-menu.png" alt="User menu with theme switcher and sign out">
</picture>
