# Users

- [Account features](#account-features)

The built-in panel login uses the application’s users and session. Define a panel access rule before allowing users into the dashboard.

```csharp
panel.Login()
     .Profile()
     .Access(_ => DotBlaze.Gate.Allows("viewPanel"));
```

`.Login()` enables a branded sign-in page at the panel's path, such as `/admin/login`. Set `.LoginRouteSlug("sign-in")` to use `/admin/sign-in`. Panels without `.Login()` use the application's configured login URL. All panels share the application's user accounts and session.

The form supports email, password and remember me. The panel checks its access rule before signing in the user. Accounts with confirmed two-factor authentication complete a second step on the same page using an authenticator or recovery code. Successful sign-in returns to the requested panel URL, or the panel dashboard for direct visits. The default sign-out action posts to `/admin/logout` and returns to the panel login page.

For a custom Blade form, pass its view path to `.Login("/Views/Admin/SignIn.blade.html")`. The view receives a `PanelLoginView` with the panel, email, remember selection, error message and challenge state. Post to `Panel.LoginPath` with an antiforgery token. Use `email`, `password` and `remember` for sign-in, or `code` for the second factor.

<a name="account-features"></a>

## Account features

Enable `.Registration()`, `.PasswordReset()` or `.EmailVerification()` on the provider when the application needs these flows. Configure mail delivery for emailed verification and reset links. See [multi-factor authentication](panel-users-multi-factor-authentication.md) for a second sign-in step.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/user-menu-dark.png">
  <img src="images/panel/user-menu.png" alt="User menu with theme switcher and sign out">
</picture>
