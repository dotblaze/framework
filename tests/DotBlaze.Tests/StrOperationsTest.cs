using System.Text.RegularExpressions;
using DotBlaze.Support;

namespace DotBlaze.Tests;

public class StrOperationsTest
{
    [Fact]
    public void Delimiters_and_chops_handle_missing_empty_and_multiple_matches()
    {
        Assert.Equal("name", Str.AfterLast("app.user.name", "."));
        Assert.Equal("app.user", Str.BeforeLast("app.user.name", "."));
        Assert.Equal("abc", Str.AfterLast("abc", ""));
        Assert.Equal("abc", Str.BeforeLast("abc", "missing"));
        Assert.Equal("first", Str.BetweenFirst("[first][last]", "[", "]"));
        Assert.Equal("abc", Str.BetweenFirst("abc]", "[", "]"));
        Assert.Equal("abc]", Str.BetweenFirst("abc]", "", "]"));
        Assert.Equal("name", Str.ChopStart("https://name", new[] { "http://", "https://" }));
        Assert.Equal("file", Str.ChopEnd("file.php", new[] { ".cs", ".php" }));
        Assert.Equal("https://name", Str.ChopStart("https://https://name", "https://"));
        Assert.Equal("file.php", Str.ChopEnd("file.php.php", ".php"));
        Assert.Equal("name", Str.ChopStart("name", ""));
    }

    [Fact]
    public void Predicates_use_ordinal_matching_and_empty_needles_never_match()
    {
        Assert.True(Str.Contains("Hello World", "WORLD", true));
        Assert.False(Str.Contains("Hello World", "WORLD"));
        Assert.True(Str.Contains("Hello World", new[] { "other", "World" }));
        Assert.True(Str.ContainsAll("Hello World", new[] { "hello", "world" }, true));
        Assert.True(Str.ContainsAll("Hello", "Hell"));
        Assert.False(Str.ContainsAll("Hello", Array.Empty<string>()));
        Assert.False(Str.ContainsAll("Hello", new[] { "Hell", "" }));
        Assert.True(Str.DoesntContain("Hello", new[] { "x", "y" }));
        Assert.True(Str.DoesntContain("Hello", ""));
        Assert.True(Str.StartsWith("Hello", new[] { "x", "He" }));
        Assert.True(Str.EndsWith("Hello", new[] { "x", "lo" }));
        Assert.True(Str.DoesntStartWith("Hello", "he"));
        Assert.True(Str.DoesntStartWith("Hello", new[] { "", "x" }));
        Assert.True(Str.DoesntEndWith("Hello", "LO"));
        Assert.True(Str.DoesntEndWith("Hello", new[] { "", "x" }));
        Assert.False(Str.StartsWith("Hello", ""));
        Assert.False(Str.EndsWith("Hello", ""));
    }

    [Fact]
    public void Wildcards_are_anchored_literal_except_star_and_can_match_newlines()
    {
        Assert.True(Str.Is("users.*", "users.create"));
        Assert.True(Str.Is("a*b", "a\nb"));
        Assert.True(Str.Is(new[] { "x", "HELLO*" }, "hello world", true));
        Assert.True(Str.Is("", ""));
        Assert.False(Str.Is("users.*", "usersXcreate"));
        Assert.False(Str.Is("hello", "hello\n"));
        Assert.False(Str.Is(Array.Empty<string>(), "hello"));
        Assert.False(Str.Is("?", "a"));
    }

    [Theory]
    [InlineData("{}", true)]
    [InlineData("[1,null]", true)]
    [InlineData("null", true)]
    [InlineData("42", true)]
    [InlineData("\"text\"", true)]
    [InlineData("{broken}", false)]
    [InlineData("", false)]
    [InlineData("{} {}", false)]
    public void Json_accepts_any_valid_json_value(string value, bool expected) => Assert.Equal(expected, Str.IsJson(value));

    [Fact]
    public void Ascii_and_urls_are_validated()
    {
        Assert.True(Str.IsAscii("a\0\u007f"));
        Assert.False(Str.IsAscii("é"));
        Assert.True(Str.IsUrl("https://example.com/path?q=hello%20world#part"));
        Assert.True(Str.IsUrl("http://localhost:8080"));
        Assert.True(Str.IsUrl("ftp://example.com", new[] { "FTP" }));
        Assert.False(Str.IsUrl("ftp://example.com", new[] { "https" }));
        Assert.False(Str.IsUrl("example.com"));
        Assert.False(Str.IsUrl("https://example.com/a b"));
        Assert.False(Str.IsUrl("https://"));
        Assert.False(Str.IsUrl("javascript:alert(1)"));
    }

    [Fact]
    public void Indexing_and_slicing_use_codepoints_not_utf16_units()
    {
        const string text = "A😀é日Z";
        Assert.Equal(5, Str.Length(text));
        Assert.Equal(2, Str.Length("é"));
        Assert.Equal("😀", Str.CharAt(text, 1));
        Assert.Equal("Z", Str.CharAt(text, -1));
        Assert.Null(Str.CharAt(text, 5));
        Assert.Null(Str.CharAt(text, -6));
        Assert.Null(Str.CharAt("", 0));
        Assert.Equal("😀é日", Str.Substr(text, 1, -1));
        Assert.Equal("日Z", Str.Substr(text, -2));
        Assert.Equal("", Str.Substr(text, 100));
        Assert.Equal(text, Str.Substr(text, int.MinValue));
        Assert.Equal("", Str.Substr(text, 0, int.MinValue));
        Assert.Equal("😀é日Z", Str.Substr(text, 1, int.MaxValue));
        Assert.Equal(2, Str.Position(text, "é"));
        Assert.Equal(3, Str.Position(text, "日", -2));
        Assert.Null(Str.Position(text, "A", 1));
        Assert.Equal(5, Str.Position(text, "", 5));
        Assert.Throws<ArgumentOutOfRangeException>(() => Str.Position(text, "A", -6));
        Assert.Equal("A😀", Str.Take(text, 2));
        Assert.Equal("日Z", Str.Take(text, -2));
        Assert.Equal("", Str.Take(text, 0));
        Assert.Equal("Z日é😀A", Str.Reverse(text));
    }

    [Fact]
    public void Substring_counts_and_replacement_handle_negative_offsets_and_lengths()
    {
        Assert.Equal(2, Str.SubstrCount("😀aaa😀aa", "aa"));
        Assert.Equal(1, Str.SubstrCount("😀aaa😀aa", "aa", 4));
        Assert.Equal(1, Str.SubstrCount("😀aaa😀aa", "aa", 0, 4));
        Assert.Throws<ArgumentException>(() => Str.SubstrCount("abc", ""));
        Assert.Equal("A!Z", Str.SubstrReplace("A😀é日Z", "!", 1, 3));
        Assert.Equal("A😀é!", Str.SubstrReplace("A😀é日Z", "!", -2));
        Assert.Equal("A!Z", Str.SubstrReplace("A😀é日Z", "!", 1, -1));
        Assert.Equal("A!😀é日Z", Str.SubstrReplace("A😀é日Z", "!", 1, 0));
        Assert.Equal("abc!", Str.SubstrReplace("abc", "!", 100));
    }

    [Fact]
    public void Casing_and_initials_preserve_unicode_and_offer_documented_title_rules()
    {
        Assert.Equal("école", Str.Lower("ÉCOLE"));
        Assert.Equal("ÉCOLE", Str.Upper("école"));
        Assert.Equal("éCOLE", Str.Lcfirst("ÉCOLE"));
        Assert.Equal("École", Str.Ucfirst("école"));
        Assert.Equal("", Str.Ucfirst(""));
        Assert.Equal("😀hello", Str.Ucfirst("😀hello"));
        Assert.Equal("Hello WORLD", Str.Ucwords("hello WORLD"));
        Assert.Equal("Hello-World", Str.Ucwords("hello-world", "-"));
        Assert.Equal("The Quick Brown Fox", Str.Title("THE QUICK brown fox"));
        Assert.Equal("The Lord of the Rings", Str.Apa("the lord of the rings"));
        Assert.Equal("War: The Art of Peace", Str.Apa("war: the art of peace"));
        Assert.Equal("State-of-the-Art", Str.Apa("state-of-the-art"));
        Assert.Equal(" \t", Str.Apa(" \t"));
        Assert.Equal("j😀é", Str.Initials(" jane  😀 \técôle"));
        Assert.Equal("JD", Str.Initials("jane doe", true));
        Assert.Equal("", Str.Initials(" \t"));
    }

    [Fact]
    public void Trimming_includes_invisible_characters_and_custom_codepoints()
    {
        Assert.Equal("hello", Str.Trim("\0​﻿ helloㅤ\U0001D173"));
        Assert.Equal("hello ", Str.Ltrim("​ hello "));
        Assert.Equal(" hello", Str.Rtrim(" hello﻿"));
        Assert.Equal("hello", Str.Trim("😀hello😀", "😀"));
        Assert.Equal("😀hello😀", Str.Trim("😀hello😀", ""));
        Assert.Equal(" hello ", Str.Trim("xx hello xx", "x"));
        Assert.Equal("a b c", Str.Squish("​ a\t\r\n bㅤc﻿"));
    }

    [Fact]
    public void Replacements_distinguish_sequential_arrays_and_simultaneous_swap()
    {
        Assert.Equal(" ", Str.Remove("Ab aB", "ab", false));
        Assert.Equal(" world", Str.Remove("hello world", new[] { "he", "llo" }));
        Assert.Equal("XY XY", Str.Replace("ab AB", "ab", "XY", false));
        Assert.Equal("abc", Str.Replace("abc", "", "x"));
        Assert.Equal("xx", Str.Replace("ab", new[] { "a", "b" }, "x"));
        Assert.Equal("c", Str.Replace("ab", new[] { "a", "b" }, new[] { "c" }));
        Assert.Equal("c c", Str.Replace("a b", new[] { "a", "b" }, new[] { "b", "c" }));
        Assert.Equal("b a", Str.Swap("a b", new Dictionary<string, string> { ["a"] = "b", ["b"] = "a" }));
        Assert.Equal("longshort", Str.Swap("aba", new Dictionary<string, string> { ["a"] = "short", ["ab"] = "long" }));
        Assert.Equal("abc", Str.Swap("abc", new Dictionary<string, string> { [""] = "x" }));
        Assert.Equal("? then B then ?", Str.ReplaceArray("? then ? then ?", "?", new[] { "?", "B" }));
        Assert.Equal("xaa", Str.ReplaceFirst("aaa", "a", "x"));
        Assert.Equal("aax", Str.ReplaceLast("aaa", "a", "x"));
        Assert.Equal("xaa", Str.ReplaceStart("aaa", "a", "x"));
        Assert.Equal("aax", Str.ReplaceEnd("aaa", "a", "x"));
        Assert.Equal("aaa", Str.ReplaceStart("aaa", "b", "x"));
        Assert.Equal("aaa", Str.ReplaceEnd("aaa", "", "x"));
        Assert.Equal("😀😀", Str.Repeat("😀", 2));
        Assert.Equal("", Str.Repeat("abc", 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => Str.Repeat("abc", -1));
    }

    [Fact]
    public void Regex_helpers_use_dotnet_patterns_captures_and_callbacks()
    {
        Assert.Equal("42", Str.Match(@"id=(\d+)", "id=42"));
        Assert.Equal("42", Str.Match(@"\d+", "id=42"));
        Assert.Equal("", Str.Match(@"\d+", "none"));
        Assert.Equal(new[] { "1", "2" }, Str.MatchAll(@"id=(\d+)", "id=1 id=2"));
        Assert.Equal(new[] { "1", "2" }, Str.MatchAll(@"\d+", "id=1 id=2"));
        Assert.Empty(Str.MatchAll(@"\d+", "none"));
        Assert.True(Str.IsMatch(@"\d+", "id=42"));
        Assert.True(Str.IsMatch(new[] { "nomatch", @"\d+" }, "id=42"));
        Assert.Equal("a[1]b[2]", Str.ReplaceMatches("a1b2", @"(\d)", "[$1]"));
        Assert.Equal("a2b3", Str.ReplaceMatches("a1b2", @"\d", m => (int.Parse(m.Value) + 1).ToString()));
        Assert.Throws<RegexParseException>(() => Str.IsMatch("[", "text"));
        Assert.Throws<RegexMatchTimeoutException>(() => Str.IsMatch(@"(a+)+$", new string('a', 20000) + "!"));
    }

    [Fact]
    public void Padding_uses_unicode_width_and_multicharacter_pads()
    {
        Assert.Equal("😀éé😀é", Str.PadBoth("é", 5, "😀é"));
        Assert.Equal("abxaba", Str.PadBoth("x", 6, "ab"));
        Assert.Equal("😀😀x", Str.PadLeft("x", 3, "😀"));
        Assert.Equal("x😀😀", Str.PadRight("x", 3, "😀"));
        Assert.Equal("abc", Str.PadBoth("abc", 1));
        Assert.Throws<ArgumentException>(() => Str.PadRight("x", 2, ""));
    }

    [Fact]
    public void Wrapping_and_deduplication_treat_tokens_literally()
    {
        Assert.Equal("/path", Str.Start("///path", "/"));
        Assert.Equal("path/", Str.Finish("path///", "/"));
        Assert.Equal("path", Str.Start("path", ""));
        Assert.Equal("path", Str.Finish("path", ""));
        Assert.Equal("<name>", Str.Wrap("name", "<", ">"));
        Assert.Equal("\"name\"", Str.Wrap("name", "\""));
        Assert.Equal("name", Str.Unwrap("<name>", "<", ">"));
        Assert.Equal("name", Str.Unwrap("<name", "<", ">"));
        Assert.Equal("name", Str.Unwrap("\"name\"", "\""));
        Assert.Equal("one two", Str.Deduplicate("one   two"));
        Assert.Equal("a$b", Str.Deduplicate("a$$$b", "$"));
        Assert.Equal("ababx", Str.Deduplicate("ababababx", "abab"));
        Assert.Equal("a b-c", Str.Deduplicate("a  b---c", new[] { " ", "-" }));
        Assert.Equal("abc", Str.Deduplicate("abc", ""));
    }

    [Fact]
    public void Excerpts_are_case_insensitive_radius_bounded_and_unicode_safe()
    {
        Assert.Equal("...is a beautiful morn...", Str.Excerpt("This is a beautiful morning", "beautiful", 5));
        Assert.Equal("...😀HELLO😀...", Str.Excerpt("xx😀HELLO😀yy", "hello", 1));
        Assert.Equal("...HELLO...", Str.Excerpt("xxHELLOyy", "hello", 0));
        Assert.Equal("HELLO", Str.Excerpt(" HELLO ", "hello"));
        Assert.Null(Str.Excerpt("hello", "missing"));
        Assert.Throws<ArgumentOutOfRangeException>(() => Str.Excerpt("hello", "hello", -1));
    }

    [Fact]
    public void Word_operations_preserve_long_words_unless_cutting_is_requested()
    {
        Assert.Equal(4, Str.WordCount("Hello, world! déjà-vu isn't"));
        Assert.Equal(2, Str.WordCount("word1 word2", "0123456789"));
        Assert.Equal("Hello\nworld", Str.WordWrap("Hello world", 5));
        Assert.Equal("longword\nhi", Str.WordWrap("longword hi", 4));
        Assert.Equal("long\nword\nhi", Str.WordWrap("longword hi", 4, cutLongWords: true));
        Assert.Equal("😀é|日x", Str.WordWrap("😀é日x", 2, "|", true));
        Assert.Equal("one\ntwo\nthree", Str.WordWrap("one two\nthree", 3));
        Assert.Equal("", Str.WordWrap("", 3));
        Assert.Throws<ArgumentOutOfRangeException>(() => Str.WordWrap("a", 0));
        Assert.Throws<ArgumentException>(() => Str.WordWrap("a", 2, ""));
    }
}
