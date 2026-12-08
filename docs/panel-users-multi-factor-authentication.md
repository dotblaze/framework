# Multi-factor authentication

- [Persist email enrollment](#persist-email-enrollment)
- [Require enrollment](#require-enrollment)

Give users a choice of an authenticator app or an email code, and manage enrollment from the panel profile.

Enable both enrollment methods on the built-in profile page:

```csharp
panel.Login().Profile().MultiFactorAuthentication();
```

Use `MultiFactorAuthentication(required: true)` to require enrollment before accessing panel resources. Users who already have an application session must still satisfy the panel challenge. The setting applies to this panel; the application controls its own sign-in routes.

- For an authenticator app, implement `ITwoFactorAuthenticatable` on the user model and add the [two-factor columns](two-factor.md). Under **Profile → Manage multi-factor authentication**, enter the current password, add the setup key to the authenticator and confirm a code. Save the eight recovery codes shown after confirmation. Regenerating them replaces the previous set.
- For email, implement `DotBlaze.Panel.IPanelEmailMfa` with an `Email` address and a persisted `bool PanelEmailMfaEnabled` property. Add a boolean `panel_email_mfa_enabled` column defaulting to false, and keep the property out of mass assignment. Confirm a code sent to the account address to enable it. During sign-in, select **Email me a code**. Email codes expire after five minutes and are bound to the panel, session and purpose.

<a name="persist-email-enrollment"></a>

## Persist email enrollment

Add the property to the user that implements `IPanelEmailMfa`. Keep it outside the list of fillable attributes.

```csharp
[Hidden] public bool PanelEmailMfaEnabled { get; set; }
```

In the migration, add a default for existing accounts and remove the column on rollback.

```csharp
public override void Up() => Schema.Table("users", table =>
    table.Boolean("panel_email_mfa_enabled").Default(false));
public override void Down() => Schema.Table("users", table =>
    table.DropColumn("panel_email_mfa_enabled"));
```

Apply the migration before enabling MFA. Configure a working mail transport for email codes. Multi-instance deployments need shared session and cache storage with atomic add and lock support. The sample migration is `AddPanelEmailMfa`.

<a name="require-enrollment"></a>

## Require enrollment

```csharp
panel.Login().Profile().MultiFactorAuthentication(required: true);
```

An unenrolled user must set up a method to enter the panel. With required MFA, the user must retain at least one method. Test an account with email enabled, an account with an authenticator, and a fresh session that signs in with a recovery code. Each recovery code can be used once.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/mfa-profile-dark.png">
  <img src="images/panel/mfa-profile.png" alt="The panel profile showing authenticator and email enrollment controls">
</picture>
