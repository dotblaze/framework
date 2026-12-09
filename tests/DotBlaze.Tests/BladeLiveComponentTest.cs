using DotBlaze.Build;

namespace DotBlaze.Tests;

public class BladeLiveComponentTest
{
    const string Path = "resources/views/live/user-card.blade.html";

    static (string? CSharp, string Blade) Split(string source, string path = Path) =>
        BladeCompiler.SplitLiveComponent(source, path, "Blog", "/app/" + path);

    static int Lines(string s) => s.Split('\n').Length;

    [Fact]
    public void A_code_block_becomes_a_partial_class_and_the_view_gets_it_as_model()
    {
        var source = "@using Blog.Models\n\n@code {\n    public int Count { get; set; }\n}\n\n<div>{{ Model.Count }}</div>\n";
        var (cs, blade) = Split(source);

        Assert.NotNull(cs);
        Assert.Contains("namespace Blog.LiveComponents", cs);
        Assert.Contains("[global::DotBlaze.LiveName(\"user-card\")]", cs);
        Assert.Contains("public partial class UserCard : global::DotBlaze.LiveComponent", cs);
        Assert.Contains("    using DotBlaze;\n", cs);
        Assert.Contains("#line 1 \"/app/" + Path + "\"\n    using Blog.Models;\n", cs);
        Assert.Contains("#line 3 \"/app/" + Path + "\"\n\n    public int Count { get; set; }\n", cs);

        Assert.Equal(Lines(source), Lines(blade));
        var lines = blade.Split('\n');
        Assert.Equal("@using Blog.Models", lines[0]);
        Assert.Equal("@model Blog.LiveComponents.UserCard", lines[2]);
        Assert.Equal("<div>{{ Model.Count }}</div>", lines[6]);
        Assert.DoesNotContain("@code", blade);
        BladeCompiler.Compile(blade, Path);
    }

    [Fact]
    public void Inherits_names_the_component_base_class()
    {
        var source = "{{-- a card --}}\n@inherits LiveComponent<UserCard>\n@code {\n}\n<div></div>";
        var (cs, blade) = Split(source);

        Assert.Contains("public partial class UserCard : \n#line 2 \"/app/" + Path + "\"\nLiveComponent<UserCard>\n#line default", cs);
        Assert.DoesNotContain("@inherits", blade);
        Assert.Equal(Lines(source), Lines(blade));
    }

    [Fact]
    public void Braces_in_strings_chars_and_comments_do_not_close_the_block()
    {
        var source = "@code {\n    string A = \"}\";\n    char B = '}';\n    string C = @\"}\"\"}\";\n    string D = $\"{A}}}\";\n    string E = \"\"\"\n }\n \"\"\";\n    // }\n    /* } */\n    void F() { }\n}\n<div></div>";
        var (cs, blade) = Split(source);

        Assert.Contains("void F() { }", cs);
        Assert.EndsWith("\n<div></div>", blade);
        Assert.Equal(Lines(source), Lines(blade));
    }

    [Fact]
    public void Views_without_a_leading_code_block_are_unchanged()
    {
        const string plain = "@model Counter\n<div>@code</div>";
        Assert.Equal((null, plain), Split(plain));
        const string late = "<div></div>\n@code {\n}";
        Assert.Equal((null, late), Split(late));
        const string email = "@codeword";
        Assert.Equal((null, email), Split(email));
    }

    [Fact]
    public void An_unclosed_code_block_is_an_error_at_its_line()
    {
        var error = Assert.Throws<BladeException>(() => Split("\n\n@code {\n  void A() {\n"));
        Assert.Equal(3, error.Line);
        Assert.Equal("BLADE001", error.Code);
    }

    [Theory]
    [InlineData("resources/views/posts/card.blade.html")]
    [InlineData("resources/views/live/admin/card.blade.html")]
    [InlineData("resources/views/live/UserCard.blade.html")]
    [InlineData("resources/views/live/user_card.blade.html")]
    public void Single_file_components_must_be_kebab_case_files_directly_in_the_live_folder(string path)
    {
        var error = Assert.Throws<BladeException>(() => Split("@code {\n}\n<div></div>", path));
        Assert.Equal("BLADE003", error.Code);
        Assert.Equal(1, error.Line);
    }

    [Fact]
    public void Windows_line_endings_and_paths_are_accepted()
    {
        var (cs, blade) = BladeCompiler.SplitLiveComponent("@code {\r\n}\r\n<div></div>", "resources\\views\\live\\card.blade.html", "Blog");
        Assert.Contains("public partial class Card", cs);
        Assert.Equal("@model Blog.LiveComponents.Card\n\n<div></div>", blade);
    }
}
