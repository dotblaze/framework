using System.Security.Cryptography;
using System.Text;
using FluentValidation;

namespace DotBlaze;

/// <summary>
/// Rules for new passwords, to combine with <c>MinimumLength</c>:
/// <c>r.Field(x => x.Password).NotEmpty().MinimumLength(12).MixedCase().Numbers().Uncompromised()</c>.
/// </summary>
public static class PasswordRules
{
    /// <summary>At least one letter, of any alphabet.</summary>
    public static IRuleBuilderOptions<T, string?> Letters<T>(this IRuleBuilder<T, string?> rule) =>
        rule.Contains(char.IsLetter, "'{PropertyName}' must contain at least one letter.");

    /// <summary>At least one uppercase and one lowercase letter.</summary>
    public static IRuleBuilderOptions<T, string?> MixedCase<T>(this IRuleBuilder<T, string?> rule) =>
        rule.Must(v => v is null || (v.Any(char.IsUpper) && v.Any(char.IsLower))).WithMessage("'{PropertyName}' must contain at least one uppercase and one lowercase letter.");

    /// <summary>At least one digit.</summary>
    public static IRuleBuilderOptions<T, string?> Numbers<T>(this IRuleBuilder<T, string?> rule) =>
        rule.Contains(char.IsNumber, "'{PropertyName}' must contain at least one number.");

    /// <summary>At least one character that is not a letter, digit, or space.</summary>
    public static IRuleBuilderOptions<T, string?> Symbols<T>(this IRuleBuilder<T, string?> rule) =>
        rule.Contains(c => char.IsPunctuation(c) || char.IsSymbol(c), "'{PropertyName}' must contain at least one symbol.");

    /// <summary>
    /// The password does not appear in known data leaks more than <paramref name="threshold"/> times. This asks the
    /// haveibeenpwned.com service, which only receives the first 5 characters of the password's SHA-1 hash. The password is
    /// accepted when the service cannot be reached. Needs asynchronous validation (as form requests use).
    /// </summary>
    public static IRuleBuilderOptions<T, string?> Uncompromised<T>(this IRuleBuilder<T, string?> rule, int threshold = 0) =>
        rule.MustAsync(async (value, _) => string.IsNullOrEmpty(value) || await Leaks(value) <= threshold)
            .WithMessage("The given '{PropertyName}' has appeared in a data leak. Please choose a different one.");

    static IRuleBuilderOptions<T, string?> Contains<T>(this IRuleBuilder<T, string?> rule, Func<char, bool> character, string message) =>
        rule.Must(v => v is null || v.Any(character)).WithMessage(message);

    static async Task<long> Leaks(string password)
    {
        var hash = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(password)));
        try
        {
            // Padding makes every response about the same size, so its length does not hint at the hash either.
            var response = await Http.Timeout(5).WithHeaders(new Dictionary<string, string> { ["Add-Padding"] = "true" })
                .Get("https://api.pwnedpasswords.com/range/" + hash[..5]);
            if (!response.Successful()) return 0;
            foreach (var line in response.Body.Split('\n'))
                if (line.Split(':') is [var suffix, var count] && suffix.Equals(hash[5..], StringComparison.OrdinalIgnoreCase) && long.TryParse(count, out var times)) return times;
            return 0;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { return 0; }
    }
}
