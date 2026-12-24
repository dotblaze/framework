---
name: dusk-testing
description: Write browser tests with DotBlaze.Dusk. Use it when a test needs JavaScript or a real page, for example Live components, dialogs, and uploads. Use normal HTTP tests for everything else.
---

# Browser tests

```csharp
public class LoginTest(DuskApp<Program> app) : IClassFixture<DuskApp<Program>>
{
    [Fact]
    public async Task Users_can_log_in()
    {
        await app.RefreshDatabase();
        await app.Run(() => User.Factory().Create(new { Email = "ali@example.com", Password = Hash.Make("password123") }));

        await app.Browse(browser => browser.Visit("/login")
            .Type("Email", "ali@example.com").Type("Password", "password123").Press("Log in")
            .AssertPathIs("/posts"));
    }
}
```

## Rules

- Put `dusk="save"` on elements and find them with `@save`. Classes and texts change.
- Steps and assertions wait by themselves. Do not use `Pause`.
- Use `LoginAs(user)` unless the test is about logging in.
- Fakes such as `Mail.Fake()` do not reach the application. Check the database or the `array` mailer.
- After a failure, look at the screenshot, page source, and console log that its message names.

Look up the assertions with `search-docs`, for example `["dusk assertions", "dusk pages"]`.
