namespace DotBlaze;

/// <summary>A random inspiring quote, like Laravel's <c>Inspiring::quote()</c>; the template's <c>inspire</c> command prints one.</summary>
public static class Inspiring
{
    static readonly string[] Quotes =
    [
        "The journey of a thousand miles begins with one step. - Lao Tzu",
        "Well begun is half done. - Aristotle",
        "Simplicity is the ultimate sophistication. - Leonardo da Vinci",
        "Knowing is not enough; we must apply. Being willing is not enough; we must do. - Leonardo da Vinci",
        "Very little is needed to make a happy life. - Marcus Aurelius",
        "Waste no more time arguing about what a good man should be. Be one. - Marcus Aurelius",
        "It is quality rather than quantity that matters. - Seneca",
        "Luck is what happens when preparation meets opportunity. - Seneca",
        "Nothing in life is to be feared, it is only to be understood. - Marie Curie",
        "The unexamined life is not worth living. - Socrates",
    ];

    /// <summary>One of the quotes, chosen at random.</summary>
    public static string Quote() => Quotes[Random.Shared.Next(Quotes.Length)];

    /// <summary>Every quote <see cref="Quote"/> chooses from.</summary>
    public static IReadOnlyList<string> All => Quotes;
}
