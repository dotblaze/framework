using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using DotBlaze.Settings;

namespace DotBlaze.LocalizationManager;

public sealed class Catalog(string locale, IReadOnlyDictionary<string, string> fallback, IReadOnlyDictionary<string, string> translations)
{
    public static async Task<Catalog> FromJson(string locale, Stream defaults, Stream localized)
    {
        static async Task<Dictionary<string, string>> Load(Stream stream) =>
            await System.Text.Json.JsonSerializer.DeserializeAsync<Dictionary<string, string>>(stream)
                ?? throw new InvalidDataException("Expected a flat translation dictionary.");
        var primary = await Load(defaults);
        if (primary.Values.Any(value => value == null)) throw new InvalidDataException("Expected a default translation string.");
        var secondary = await Load(localized);
        foreach (var (key, value) in secondary)
            if (value == null || primary.TryGetValue(key, out var original) && !Tokens(value).SequenceEqual(Tokens(original)))
                throw new InvalidDataException("Invalid translation placeholders.");
        return new(locale, primary, secondary);
    }
    public async Task ExportJson(Stream output)
    {
        var values = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var pair in translations) values[pair.Key] = pair.Value;
        foreach (var key in fallback.Keys) values[key] = (await Resolve(key)).Value;
        await System.Text.Json.JsonSerializer.SerializeAsync(output, values, new System.Text.Json.JsonSerializerOptions { WriteIndented = true });
    }

    public IEnumerable<string> Keys => fallback.Keys.Order(StringComparer.Ordinal);
    public Task<SettingValue<string>> Resolve(string key) => Entry(key).ReadFresh();
    public IEnumerable<string> Missing => fallback.Keys.Except(translations.Keys);
    static IEnumerable<string> Tokens(string value) => Regex.Matches(value, @"(?<!\w):\w+|\{\w+\}").Select(m => m.Value).Order();
    public Setting<string> Entry(string key)
    {
        var original = fallback[key];
        // Keep existing overrides. A separate prefix prevents collisions with literal catalog keys.
        var settingKey = Regex.IsMatch(key, @"\A[a-z0-9._-]{0,123}\z")
            ? "lang." + key
            : "lang-key." + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(key)));
        return new(settingKey, translations.GetValueOrDefault(key, original),
            value => value != null && Tokens(value).SequenceEqual(Tokens(original)), "locale:" + locale.ToLowerInvariant());
    }
}
