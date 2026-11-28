using System.Text;
using System.Text.RegularExpressions;
using DotBlaze.Support;

namespace DotBlaze.Tests;

public class StrIntegrationsTest
{
    [Fact]
    public void Ascii_transliterates_scripts_and_German_locales()
    {
        Assert.Equal("Cafe Strasse", Str.Ascii("Café Straße"));
        Assert.Equal("aerger OEL", Str.Ascii("ärger ÖL", "de-DE"));
        Assert.Equal("anthropoi", Str.Ascii("άνθρωποι"));
        Assert.All(Str.Ascii("北京 Москва").ToCharArray(), c => Assert.True(char.IsAscii(c)));
    }

    [Fact]
    public void Transliterate_handles_unknown_scalars_and_combining_marks()
    {
        Assert.Equal("Cafe", Str.Transliterate("Cafe\u0301"));
        Assert.Equal("a?b", Str.Transliterate("a\uE000b"));
        Assert.Equal("a[unknown]b", Str.Transliterate("a\uE000b", "[unknown]"));
        Assert.Equal("ABC", Str.Transliterate("ＡＢＣ", strict: true));
        Assert.Equal("Cafe", Str.Transliterate("Café", strict: true));
        Assert.Equal("a[unknown]b", Str.Transliterate("ab", "[unknown]", strict: true));
        Assert.Equal("", Str.Transliterate("\uE000", ""));
    }

    [Fact]
    public void Markdown_renders_Github_constructs_and_inline_mode_ignores_blocks()
    {
        Assert.Contains("<h1>Title</h1>", Str.Markdown("# Title"));
        Assert.Contains("<del>old</del>", Str.Markdown("~~old~~"));
        Assert.Contains("<table>", Str.Markdown("| a | b |\n| - | - |\n| 1 | 2 |"));
        Assert.Equal("<strong>bold</strong>", Str.InlineMarkdown("**bold**"));
        Assert.Equal("# <strong>not heading</strong>", Str.InlineMarkdown("# **not heading**"));
        Assert.DoesNotContain("<ul>", Str.InlineMarkdown("- item"));
    }

    [Fact]
    public void Markdown_raw_html_is_configurable_and_safe_by_default()
    {
        Assert.DoesNotContain("<script", Str.Markdown("<script>alert(1)</script>"));
        Assert.Equal("hello", Str.InlineMarkdown("<b>hello</b>"));
        Assert.Contains("&lt;b&gt;", Str.Markdown("<b>hello</b>", htmlInput: "escape"));
        Assert.Contains("<b>hello</b>", Str.Markdown("<b>hello</b>", htmlInput: "allow"));
        Assert.Throws<ArgumentException>(() => Str.Markdown("hello", htmlInput: "invalid"));
    }

    [Theory]
    [InlineData("javascript:alert%281%29")]
    [InlineData("jav&#x61;script:alert%281%29")]
    [InlineData("JaVaScRiPt:alert%281%29")]
    [InlineData("data:text/html;base64,PHNjcmlwdD4=")]
    [InlineData("vbscript:evil")]
    public void Markdown_blocks_unsafe_links_and_images(string url)
    {
        Assert.Contains("href=\"\"", Str.Markdown($"[link]({url})"));
        Assert.Contains("src=\"\"", Str.Markdown($"![image]({url})"));
        Assert.DoesNotContain("href=\"\"", Str.Markdown($"[link]({url})", allowUnsafeLinks: true));
    }

    [Fact]
    public void Markdown_preserves_safe_relative_and_absolute_urls()
    {
        Assert.Contains("href=\"https://example.com\"", Str.Markdown("[link](https://example.com)"));
        Assert.Contains("href=\"/path?q=1\"", Str.Markdown("[link](/path?q=1)"));
        Assert.Contains("href=\"\"", Str.Markdown("<javascript:evil>"));
    }

    [Fact]
    public void StripTags_uses_HTML_parsing_and_preserves_allowed_tags()
    {
        Assert.Equal("hello world", Str.StripTags("<p title='a>b'>hello <b>world</b></p><!-- comment -->"));
        Assert.Equal("hello <b class=\"x\">world</b>", Str.StripTags("<p>hello <b class='x'>world</b></p>", "<b>"));
        Assert.Equal("A &amp; B", Str.StripTags("<b>A &amp; B</b>"));
        Assert.Equal("alert(1)", Str.StripTags("<script>alert(1)</script>"));
        Assert.Equal("hello", Str.StripTags("<div><b>hello</div>"));
        Assert.Equal("deep", Str.StripTags(string.Concat(Enumerable.Repeat("<div>", 2_000)) + "deep" + string.Concat(Enumerable.Repeat("</div>", 2_000))));
    }

    [Fact]
    public void Base64_roundtrips_UTF8_and_rejects_invalid_input()
    {
        const string input = "Hello 🌎 café";
        Assert.Equal(input, Str.FromBase64(Str.ToBase64(input)));
        Assert.Equal("", Str.FromBase64(""));
        Assert.Throws<FormatException>(() => Str.FromBase64("not base64!"));
        Assert.Throws<DecoderFallbackException>(() => Str.FromBase64("/w=="));
    }

    [Fact]
    public void Hash_is_an_invariant_lowercase_digest()
    {
        Assert.Equal("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", Str.Hash("abc"));
        Assert.Equal("900150983cd24fb0d6963f7d28e17f72", Str.Hash("abc", "MD5"));
        Assert.Equal(Str.Hash("abc"), Str.Hash("abc", "SHA-256"));
        Assert.Throws<ArgumentException>(() => Str.Hash("abc", "unknown"));
    }

    [Fact]
    public void Explode_preserves_empties_and_PHP_limits()
    {
        Assert.Equal(["", "a", "", "b", ""], Str.Explode(",a,,b,", ","));
        Assert.Equal(["a", "b,c"], Str.Explode("a,b,c", ",", 2));
        Assert.Equal(["a,b,c"], Str.Explode("a,b,c", ",", 0));
        Assert.Equal(["a", "b"], Str.Explode("a,b,c", ",", -1));
        Assert.Empty(Str.Explode("a,b,c", ",", int.MinValue));
        Assert.Empty(Str.Explode("abc", ",", -1));
        Assert.Equal([""], Str.Explode("", ","));
        Assert.Throws<ArgumentException>(() => Str.Explode("abc", ""));
    }

    [Fact]
    public void Split_uses_dotnet_regex_captures_limits_and_empty_entries()
    {
        Assert.Equal(["one", "two", ""], Str.Split("one, two,", @",\s*"));
        Assert.Equal(["a", "b"], Str.Split("a,b", "(,)"));
        Assert.Equal(["a", "b,c"], Str.Split("a,b,c", "(,)", 2));
        Assert.Equal(["", "a", "b", ""], Str.Split("ab", ""));
        Assert.Equal(["a,b"], Str.Split("a,b", ",", 1));
        Assert.Equal(["a", "b,c"], Str.Split("a,b,c", ",", 2));
        Assert.Throws<RegexParseException>(() => Str.Split("abc", "["));
        Assert.Throws<RegexMatchTimeoutException>(() => Str.Split(new string('a', 100_000) + "!", "(a+)+$"));
    }

    [Fact]
    public void Ucsplit_splits_before_each_Unicode_uppercase_character()
    {
        Assert.Equal(["Foo", "Bar", "B", "A", "Z"], Str.Ucsplit("FooBarBAZ"));
        Assert.Equal(["Äpfel", "Öl"], Str.Ucsplit("ÄpfelÖl"));
        Assert.Empty(Str.Ucsplit(""));
    }

    [Fact]
    public void Scan_handles_numbers_width_suppression_and_literal_percent()
    {
        Assert.Equal<object?>([12L, 1.5, "name"], Str.Scan("12 1.5 name", "%d %f %s"));
        Assert.Equal<object?>([255L, 63L, 16L], Str.Scan("ff 77 0x10", "%x %o %i"));
        Assert.Equal<object?>(["abc", "de", 7L], Str.Scan("abcde skip 7%", "%3s%2c %*s %d%%"));
        Assert.Equal<object?>([ulong.MaxValue], Str.Scan("-1", "%u"));
        Assert.Equal<object?>([8L, 0L, 9L], Str.Scan("010 09", "%i %i%d"));
        Assert.Equal<object?>([0, "abc", 3], Str.Scan("abc", "%n%3c%n"));
        Assert.Equal<object?>([" a"], Str.Scan(" a", "%2c"));
    }

    [Fact]
    public void Scan_supports_scansets_and_nulls_after_the_first_mismatch()
    {
        Assert.Equal<object?>(["abc", 123L, "hello world"], Str.Scan("abc123:hello world", "%[a-z]%d:%[^\n]"));
        Assert.Equal<object?>(["]-", "abc"], Str.Scan("]-abc", "%[]-]%s"));
        Assert.Equal<object?>([1L, null, null], Str.Scan("1 nope tail", "%d %d %s"));
        Assert.Equal<object?>([null, null], Str.Scan("nope", "literal %d %s"));
        Assert.Equal<object?>([2.5e-3], Str.Scan("2.5e-3", "%g"));
    }

    [Fact]
    public void Scan_supports_positional_fields_with_widths_suppression_and_missing_values()
    {
        Assert.Equal<object?>([42L, "word"], Str.Scan("word 42", "%2$s %1$d"));
        Assert.Equal<object?>([42L, "wor"], Str.Scan("word 42", "%2$3s%*c %1$d"));
        Assert.Equal<object?>([null, "word"], Str.Scan("word nope", "%2$s %1$d"));
        Assert.Equal<object?>([3, "abc"], Str.Scan("abc", "%2$3c%1$n"));
    }

    [Theory]
    [InlineData("%")]
    [InlineData("%q")]
    [InlineData("%0d")]
    [InlineData("%[abc")]
    [InlineData("%2$d")]
    [InlineData("%0$d")]
    [InlineData("%1$d %d")]
    [InlineData("%d %1$d")]
    [InlineData("%1$d %1$s")]
    [InlineData("%*1$d")]
    [InlineData("%999999999999999999$d")]
    [InlineData("%ld")]
    public void Scan_rejects_malformed_or_unsupported_formats_even_when_input_is_empty(string format) =>
        Assert.Throws<FormatException>(() => Str.Scan("", format));

    [Fact]
    public void Path_utilities_are_portable_and_lexical()
    {
        Assert.Equal("file", Str.Basename("/one/file.txt/", ".txt"));
        Assert.Equal("file.txt", Str.Basename(@"C:\one\file.txt"));
        Assert.Equal("", Str.Basename("/"));
        Assert.Equal("/one", Str.Dirname("/one/two/file.txt", 2));
        Assert.Equal(".", Str.Dirname("file.txt"));
        Assert.Equal("/", Str.Dirname("/file.txt", 4));
        Assert.Equal("/", Str.Dirname("/"));
        Assert.Equal("C:/one", Str.Dirname(@"C:\one\file.txt"));
        Assert.Equal("C:/", Str.Dirname(@"C:\one\file.txt", 5));
        Assert.Equal("one", Str.Dirname("one///file.txt"));
        Assert.Equal("/", Str.Dirname("\\"));
        Assert.Throws<ArgumentOutOfRangeException>(() => Str.Dirname("path", 0));
        Assert.Equal("User", Str.ClassBasename(@"App\Models\User"));
        Assert.Equal("User", Str.ClassBasename("App.Models.User"));
        Assert.Equal("Nested", Str.ClassBasename("App.Outer+Nested"));
    }
}
