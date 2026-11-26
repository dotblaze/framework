using System.Collections;
using System.Text;

namespace DotBlaze.Support;

/// <summary>Laravel-style naming conventions: snake_case columns, plural tables.</summary>
internal static class Naming
{
    public static string Snake(string name)
    {
        var sb = new StringBuilder(name.Length + 4);
        for (var i = 0; i < name.Length; i++)
        {
            var c = name[i];
            if (char.IsUpper(c))
            {
                var prevLowerOrDigit = i > 0 && (char.IsLower(name[i - 1]) || char.IsDigit(name[i - 1]));
                var acronymEnd = i > 0 && char.IsUpper(name[i - 1]) && i + 1 < name.Length && char.IsLower(name[i + 1]);
                if (prevLowerOrDigit || acronymEnd) sb.Append('_');
                sb.Append(char.ToLowerInvariant(c));
            }
            else sb.Append(c);
        }
        return sb.ToString();
    }

    // shortcut: simple English pluralization rules (no irregular words), use [Table] for other cases.
    public static string Plural(string word)
    {
        if (word.EndsWith('y') && word.Length > 1 && !"aeiou".Contains(word[^2])) return word[..^1] + "ies";
        if (word.EndsWith('s') || word.EndsWith('x') || word.EndsWith('z') || word.EndsWith("ch") || word.EndsWith("sh"))
            return word + "es";
        return word + "s";
    }

    public static string Singular(string word)
    {
        if (word.EndsWith("ies")) return word[..^3] + "y";
        if (word.EndsWith("ses") || word.EndsWith("xes") || word.EndsWith("zes") || word.EndsWith("ches") || word.EndsWith("shes"))
            return word[..^2];
        if (word.EndsWith('s') && !word.EndsWith("ss")) return word[..^1];
        return word;
    }

    /// <summary>"first_name", "FirstName", "firstname" are treated as the same.</summary>
    public static string Normalize(string key) => key.Replace("_", "").ToLowerInvariant();

    /// <summary>An anonymous object or dictionary becomes a name → value dictionary.</summary>
    public static Dictionary<string, object?> ToDictionary(object? values)
    {
        switch (values)
        {
            case null: return [];
            case IDictionary<string, object?> dict: return new(dict);
            case IDictionary dict:
                var result = new Dictionary<string, object?>();
                foreach (DictionaryEntry e in dict) result[e.Key.ToString()!] = e.Value;
                return result;
            default:
                return values.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance)
                    .Where(p => p.GetIndexParameters().Length == 0)
                    .ToDictionary(p => p.Name, p => p.GetValue(values));
        }
    }
}
