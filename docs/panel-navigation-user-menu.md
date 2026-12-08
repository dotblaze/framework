# User menu

Add account links and choose how the panel displays the signed-in user.

The user menu shows the avatar, the user's name, a theme switcher (light, dark, system), the profile link, your items
and "Sign out":

```csharp
panel.Profile("/settings")
     .UserMenuItems(MenuItem.Make().Label("Settings").Url("/settings").Icon("heroicon-o-cog-6-tooth"))
     .UserMenuItems(new Dictionary<string, MenuItem> { ["logout"] = MenuItem.Make().Label("Log out") })
     .LogoutUrl("/logout")
     .UserAvatarUsing(user => ((User)user).AvatarUrl);
```

The avatar comes from `UserAvatarUsing`, then `IHasAvatar.GetAvatarUrl()`, and finally the user's initials. The name
comes from `IHasName.GetPanelName()`, then a `Name` property, then `Email`. Sign out posts an antiforgery token to the panel logout route when `.Login()` is enabled. Other panels use the application's named `logout` route. An explicit sign-out URL takes priority.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/user-menu-dark.png">
  <img src="images/panel/user-menu.png" alt="User menu with theme switcher and sign out">
</picture>
