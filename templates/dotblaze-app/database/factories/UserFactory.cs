using DotBlazeApp.Models;

namespace DotBlazeApp.Database.Factories;

/// <summary>Fake users for tests and seeders: <c>await User.Factory().Create()</c>.</summary>
public class UserFactory : Factory<User>
{
    // Hashing is deliberately slow; hash the default password once.
    static string? password;

    public override User Definition() => new()
    {
        Name = Faker.Name.FullName(),
        Email = Faker.Internet.Email(uniqueSuffix: Guid.NewGuid().ToString("N")[..8]),
        EmailVerifiedAt = DateTime.UtcNow,
        Password = password ??= Hash.Make("password"),
    };

    /// <summary>A user who has not verified the email address yet.</summary>
    public UserFactory Unverified() => (UserFactory)State(u => u.EmailVerifiedAt = null);
}
