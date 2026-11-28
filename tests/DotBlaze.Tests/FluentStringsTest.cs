using DotBlaze.Support;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection;

namespace DotBlaze.Tests;

public class FluentStringsTest
{
    [Fact]
    public void Documented_laravel_method_surface_is_present()
    {
        const string shared = "After AfterLast Apa Ascii Before BeforeLast Between BetweenFirst Camel CharAt ChopStart ChopEnd Contains ContainsAll Counted DoesntContain DoesntEndWith DoesntStartWith Deduplicate EndsWith Excerpt Finish FromBase64 Headline Initials InlineMarkdown Is IsAscii IsJson IsUlid IsUrl IsUuid Kebab Lcfirst Length Limit Lower Markdown Mask Match MatchAll IsMatch PadBoth PadLeft PadRight Plural Position Remove Repeat Replace ReplaceArray ReplaceFirst ReplaceLast ReplaceMatches ReplaceStart ReplaceEnd Singular Slug Snake Squish Start StartsWith Studly Substr SubstrReplace Swap Take Title ToBase64 Transliterate Trim Ltrim Rtrim Ucfirst Ucsplit Ucwords Upper Unwrap WordCount Words Wrap";
        const string staticOnly = "OrderedUuid Password PluralStudly Random Reverse SubstrCount Uuid Uuid7 Ulid WordWrap";
        const string fluentOnly = "Append Basename ClassBasename Decrypt Dirname Encrypt Exactly Explode Hash IsBlank IsNotBlank IsEmpty IsNotEmpty NewLine Pipe Prepend Scan Split StripTags Tap Test ToHtmlString ToUri When WhenContains WhenContainsAll WhenDoesntEndWith WhenDoesntStartWith WhenEmpty WhenNotEmpty WhenStartsWith WhenEndsWith WhenExactly WhenNotExactly WhenIs WhenIsAscii WhenIsUlid WhenIsUuid WhenTest";
        var staticNames = typeof(Str).GetMethods().Select(m => m.Name).ToHashSet();
        var fluentNames = typeof(Stringable).GetMethods().Select(m => m.Name).ToHashSet();
        foreach (var name in (shared + " " + staticOnly).Split(' ')) Assert.Contains(name, staticNames);
        foreach (var name in (shared + " " + fluentOnly).Split(' ')) Assert.Contains(name, fluentNames);
    }

    [Fact]
    public void Explode_transitions_to_the_existing_collection_pipeline()
    {
        var words = Str.Of(" foo bar baz ").Trim().Explode(" ");
        Assert.IsType<Collection<string>>(words);
        Assert.Equal(new[] { "FOO", "BAR", "BAZ" }, words.Map(s => s.ToUpperInvariant()).ToList());
        Assert.Equal(new[] { "foo", "bar baz" }, Str.Of("foo bar baz").Explode(" ", 2).ToList());
        Assert.Equal(new[] { "a", "", "b" }, Str.Of("a,,b").Explode(",").ToList());
        Assert.Equal(new[] { "a", "b" }, Str.Of("a b c").Explode(" ", -1).ToList());
        Assert.Throws<ArgumentException>(() => Str.Of("abc").Explode(""));
        Assert.Equal(new[] { "one", "two", "three" }, Str.Of("one, two, three").Split(@"[\s,]+").ToList());
        Assert.Equal(new[] { "Foo ", "Bar" }, Str.Of("Foo Bar").Ucsplit().ToList());
        Assert.Equal(new object?[] { "filename", "jpg" }, Str.Of("filename.jpg").Scan("%[^.].%s").ToList());
    }

    [Fact]
    public void Fluent_transformations_delegate_to_static_operations()
    {
        Assert.Equal("hello-world", Str.Of(" /Hello World/ ").Trim().Trim("/").Lower().Slug().Value);
        Assert.Equal("HELLO!", Str.Of("hello").Append("!").Upper().Value);
        Assert.Equal("a\n\n", Str.Of("a").NewLine(2).Value);
        Assert.Equal("prevalue", Str.Of("value").Prepend("pre").Value);
        Assert.Equal("file", Str.Of("path/file.txt").AfterLast("/").BeforeLast(".").Value);
        Assert.Equal("a] [b", Str.Of("[a] [b]").Between("[", "]").Value);
        Assert.Equal("a", Str.Of("[a] [b]").BetweenFirst("[", "]").Value);
        Assert.Equal("<hello>", Str.Of("hello").Wrap("<", ">").Value);
        Assert.Equal("hello", Str.Of("<hello>").Unwrap("<", ">").Value);
        Assert.Equal("a b", Str.Of("  a   b  ").Squish().Value);
        Assert.Equal("a-b", Str.Of("a---b").Deduplicate("-").Value);
        Assert.Equal("../x/", Str.Of("x").Start("../").Finish("/").Value);
        Assert.Equal("x", Str.Of("prexsuf").ChopStart("pre").ChopEnd("suf").Value);
        Assert.Equal("__x__", Str.Of("x").PadBoth(5, "_").Value);
        Assert.Equal("__x__", Str.Of("x").PadLeft(3, "_").PadRight(5, "_").Value);
        Assert.Equal("xx", Str.Of("x").Repeat(2).Value);
        Assert.Equal("a", Str.Of("abc").Remove(new[] { "b", "c" }).Value);
        Assert.Equal("axc", Str.Of("abc").Replace("B", "x", false).Value);
        Assert.Equal("a:b", Str.Of("?:?").ReplaceArray("?", new[] { "a", "b" }).Value);
        Assert.Equal("xbcx", Str.Of("abca").ReplaceFirst("a", "x").ReplaceLast("a", "x").Value);
        Assert.Equal("xbcx", Str.Of("abca").ReplaceStart("a", "x").ReplaceEnd("a", "x").Value);
        Assert.Equal("[1][2]", Str.Of("12").ReplaceMatches(@"\d", m => $"[{m.Value}]").Value);
        Assert.Equal("b a", Str.Of("a b").Swap(new Dictionary<string, string> { ["a"] = "b", ["b"] = "a" }).Value);
        Assert.Equal("😀", Str.Of("a😀b").Substr(1, 1).Value);
        Assert.Equal("axb", Str.Of("a😀b").SubstrReplace("x", 1, 1).Value);
        Assert.Equal("😀b", Str.Of("a😀b").Take(-2).Value);
        Assert.Equal("b😀a", Str.Of("a😀b").Reverse().Value);
        Assert.Equal("File", Str.Of("file").Ucfirst().Value);
        Assert.Equal("file", Str.Of("File").Lcfirst().Value);
        Assert.Equal("Hello World", Str.Of("hello world").Title().Value);
        Assert.Equal("Hello World", Str.Of("hello world").Ucwords().Value);
        Assert.Equal("The Lord of the Rings", Str.Of("the lord of the rings").Apa().Value);
        Assert.Equal("HW", Str.Of("hello world").Initials(true).Value);
        Assert.Equal("file", Str.Of("/tmp/file.txt").Basename(".txt").Value);
        Assert.Equal("/tmp", Str.Of("/tmp/file.txt").Dirname().Value);
        Assert.Equal("User", Str.Of(@"App\Models\User").ClassBasename().Value);
        Assert.Equal("foo", Str.Of("<b>foo</b>").StripTags().Value);
        Assert.Equal("cafe", Str.Of("café").Ascii().Value);
        Assert.Equal("cafe", Str.Of("café").Transliterate().Value);
        Assert.Contains("<strong>hello</strong>", Str.Of("**hello**").Markdown().Value);
        Assert.Equal("<strong>hello</strong>", Str.Of("**hello**").InlineMarkdown().Value);
        Assert.Equal("a😀", Str.Of("a😀").ToBase64().FromBase64().Value);
    }

    [Fact]
    public void Predicates_and_terminal_results_have_natural_types()
    {
        Assert.True(Str.Of("Hello").Contains("HEL", true));
        Assert.True(Str.Of("abc").ContainsAll(new[] { "a", "c" }));
        Assert.True(Str.Of("abc").DoesntContain(new[] { "x", "y" }));
        Assert.True(Str.Of("abc").StartsWith(new[] { "a", "b" }));
        Assert.True(Str.Of("abc").EndsWith("c"));
        Assert.True(Str.Of("abc").DoesntStartWith("x"));
        Assert.True(Str.Of("abc").DoesntEndWith("x"));
        Assert.True(Str.Of("abc").Exactly("abc"));
        Assert.True(Str.Of("abc").Is("a*"));
        Assert.True(Str.Of("abc").IsAscii());
        Assert.True(Str.Of("{\"a\":1}").IsJson());
        Assert.True(Str.Of("https://example.com").IsUrl());
        Assert.True(Str.Of(Str.Uuid()).IsUuid(4));
        Assert.True(Str.Of(Str.Ulid()).IsUlid());
        Assert.True(Str.Of("").IsEmpty());
        Assert.False(Str.Of(" ").IsEmpty());
        Assert.True(Str.Of(" \t").IsBlank());
        Assert.True(Str.Of("a").IsNotEmpty());
        Assert.True(Str.Of("a").IsNotBlank());
        Assert.True(Str.Of("a1").IsMatch(@"\d"));
        Assert.True(Str.Of("a1").Test(@"\d"));
        Assert.Equal("1", Str.Of("a1").Match(@"(\d)").Value);
        Assert.Equal(new[] { "1", "2" }, Str.Of("a1b2").MatchAll(@"\d").ToList());
        Assert.Equal(3, Str.Of("a😀b").Length());
        Assert.Equal("😀", Str.Of("a😀b").CharAt(1));
        Assert.Null(Str.Of("a").CharAt(10));
        Assert.Equal(2, Str.Of("a😀b").Position("b"));
        Assert.Equal(2, Str.Of("Hello world").WordCount());
        Assert.Equal("hello\nworld", Str.Of("hello world").WordWrap(5).Value);
        Assert.Equal("abc", Str.Of("abc").Excerpt("b", 10));
        Assert.Null(Str.Of("abc").Excerpt("missing"));
        Assert.Equal("https://example.com/", Str.Of("https://example.com").ToUri().AbsoluteUri);
        Assert.Equal("<b>trusted</b>", Str.Of("<b>trusted</b>").ToHtmlString().Value);
        Assert.Equal("", default(Stringable).Trim().Value);
        Assert.Equal("b", (new Stringable("a") with { Value = "b" }).Value);
        Assert.Throws<ArgumentNullException>(() => new Stringable(null!));
    }

    [Fact]
    public void All_conditional_helpers_execute_and_preserve_the_chain()
    {
        Func<Stringable, Stringable> yes = s => s.Append("!");
        Func<Stringable, Stringable> no = s => s.Append("?");
        var text = Str.Of("abc");
        Assert.Equal("abc!", text.When(true, yes, no).Value);
        Assert.Equal("abc?", text.When(false, yes, no).Value);
        Assert.Equal("abc", text.When(false, yes).Value);
        Assert.Equal("abc!", text.When(s => s.Length() == 3, yes).Value);
        Assert.Equal("abc!", text.WhenContains("b", yes).Value);
        Assert.Equal("abc!", text.WhenContainsAll(new[] { "a", "c" }, yes).Value);
        Assert.Equal("abc!", text.WhenStartsWith("a", yes).Value);
        Assert.Equal("abc!", text.WhenEndsWith("c", yes).Value);
        Assert.Equal("abc!", text.WhenDoesntStartWith("z", yes).Value);
        Assert.Equal("abc!", text.WhenDoesntEndWith("z", yes).Value);
        Assert.Equal("!", Str.Of("").WhenEmpty(yes).Value);
        Assert.Equal("abc!", text.WhenNotEmpty(yes).Value);
        Assert.Equal("abc!", text.WhenExactly("abc", yes).Value);
        Assert.Equal("abc!", text.WhenNotExactly("xyz", yes).Value);
        Assert.Equal("abc!", text.WhenIs("a*", yes).Value);
        Assert.Equal("abc!", text.WhenIsAscii(yes).Value);
        Assert.EndsWith("!", Str.Of(Str.Ulid()).WhenIsUlid(yes).Value);
        Assert.EndsWith("!", Str.Of(Str.Uuid()).WhenIsUuid(yes).Value);
        Assert.Equal("abc!", text.WhenTest("^a", yes).Value);
        string? tapped = null;
        Assert.Equal("abc", text.Tap(s => tapped = s.Value).Value);
        Assert.Equal("abc", tapped);
        Assert.Equal(3, text.Pipe(s => s.Length()));
        Assert.Equal("ABC!", text.Pipe(s => s.Value + "!").Upper().Value);
        Assert.Equal("abc", text.Value);
    }

    [Fact]
    public void Limit_slug_and_inflection_cover_extended_options()
    {
        Assert.Equal("The quick...", Str.Limit("The quick brown fox", 12, preserveWords: true));
        Assert.Equal("😀...", Str.Limit("😀xyz", 2));
        Assert.Equal("你...", Str.Limit("你好", 2));
        Assert.Throws<ArgumentOutOfRangeException>(() => Str.Limit("a", -1));
        Assert.Equal("...", Str.Limit("abc", 0));
        Assert.Equal("hello-at-world", Str.Slug("hello@world"));
        Assert.Equal("hello-world", Str.Slug("hello_world"));
        Assert.Equal("a]b", Str.Slug("a b", ']'));
        Assert.Equal("a$b", Str.Slug("a b", '$'));
        Assert.Equal("foo-dot-bar", Str.Slug("foo.bar", dictionary: new Dictionary<string, string> { ["."] = "dot" }));
        Assert.Equal("你好", Str.Slug("你好", language: null));
        Assert.Equal("foo-bar", Str.Snake("fooBar", "-"));
        Assert.Equal("children", Str.Plural("child"));
        Assert.Equal("Child", Str.Singular("Children"));
        Assert.Equal("PEOPLE", Str.Plural("PERSON"));
        Assert.Equal("person", Str.Plural("person", -1));
        Assert.Equal("UserCategories", Str.PluralStudly("UserCategory"));
        Assert.Equal("2 children", Str.Of("child").Counted(2).Value);
        Assert.Equal("2 children", Str.Of("child").Plural(2, prependCount: true).Value);
    }

    [Fact]
    public void Identifiers_and_passwords_are_valid_and_options_are_honored()
    {
        Assert.True(Str.IsUuid(Str.OrderedUuid(), 4));
        var time = DateTimeOffset.Parse("2026-01-01T00:00:00Z");
        var uuid = Str.Uuid7(time);
        Assert.True(Str.IsUuid(uuid, 7));
        var bytes = Guid.Parse(uuid).ToByteArray(bigEndian: true);
        long milliseconds = 0;
        for (var i = 0; i < 6; i++) milliseconds = (milliseconds << 8) | bytes[i];
        Assert.Equal(time.ToUnixTimeMilliseconds(), milliseconds);
        Assert.False(Str.IsUuid(uuid, 4));
        Assert.False(Str.IsUuid("invalid"));
        Assert.False(Str.IsUlid("Z" + new string('0', 25)));
        var password = Str.Password(64, spaces: true);
        Assert.Equal(64, password.Length);
        Assert.Contains(password, char.IsAsciiLetter);
        Assert.Contains(password, char.IsAsciiDigit);
        Assert.Contains(' ', password);
        Assert.Contains(password, c => !char.IsAsciiLetterOrDigit(c) && c != ' ');
        Assert.All(Str.Password(20, letters: false, symbols: false), c => Assert.True(char.IsAsciiDigit(c)));
        Assert.Equal("", Str.Password(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => Str.Password(-1));
        Assert.Throws<ArgumentException>(() => Str.Password(10, false, false, false, false));
    }

    [Fact]
    public Task Encryption_uses_framework_protection_and_rejects_tampering()
    {
        var services = new ServiceCollection().AddSingleton<IDataProtectionProvider>(new EphemeralDataProtectionProvider()).BuildServiceProvider();
        return ServiceScope.Run(services, () =>
        {
            var encrypted = Str.Of("secret 😀").Encrypt();
            Assert.Equal("secret 😀", encrypted.Decrypt().Value);
            Assert.Throws<DecryptException>(() => Str.Of("invalid").Decrypt());
            Assert.Equal("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", Str.Of("abc").Hash().Value);
            return Task.CompletedTask;
        });
    }
}
