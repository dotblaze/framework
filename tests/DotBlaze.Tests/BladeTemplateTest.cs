using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.Html;

namespace DotBlaze.Tests;

public class BladeTemplateTest
{
    public enum Status { Pending, Paid }

    public class Customer
    {
        public string Name { get; set; } = "";
        [Hidden] public string Password { get; set; } = "secret";
        public Type Kind => typeof(Customer);
        public string Greet() => "hi";
    }

    public record Line(string Product, int Quantity, decimal Price);

    static readonly object Order = new
    {
        number = "INV-7",
        customer = new Customer { Name = "Ada <Lovelace>" },
        status = Status.Paid,
        total = 1250.5m,
        lines = new List<Line> { new("Pen", 2, 1.5m), new("Book", 1, 20m) },
        notes = (string?)null,
        tags = new[] { "new", "vip" },
        meta = new Dictionary<string, object?> { ["Channel"] = "web" },
        placed = new DateTime(2026, 11, 27, 9, 30, 0),
    };

    static string Render(string template, object? data = null) => BladeTemplate.Compile(template).Render(data ?? Order);

    [Theory]
    [InlineData("Hi {{ customer.Name }}", "Hi Ada &lt;Lovelace&gt;")]
    [InlineData("Hi {!! customer.Name !!}", "Hi Ada <Lovelace>")]
    [InlineData("{{ CUSTOMER.name }}", "Ada &lt;Lovelace&gt;")]                  // names ignore case, like Blade users expect
    [InlineData("{{ lines[1].Product }} {{ tags[0] }} {{ meta.channel }} {{ meta['Channel'] }}", "Book new web web")]
    [InlineData("{{ notes ?? 'none' }} {{ notes?.Length }}|", "none |")]
    [InlineData("{{ lines.Count * 2 + 1 }} {{ total - 0.5 }} {{ 7 / 2 }} {{ 7 % 4 }}", "5 1250.0 3.5 3")]
    [InlineData("{{ 'Order ' + number }}", "Order INV-7")]
    [InlineData("{{ status == 'paid' ? 'Paid' : 'Due' }} {{ total > 1000 and not (notes != null) }}", "Paid true")]
    [InlineData("{{ customer.Name | upper }}", "ADA &lt;LOVELACE&gt;")]
    [InlineData("{{ number | lower | limit(4) }}", "inv-...")]
    [InlineData("{{ notes | default('-') }} {{ tags | join(' / ') }} {{ lines | count }}", "- new / vip 2")]
    [InlineData("{{ total | number(2) }} {{ placed | date('yyyy-MM-dd HH:mm') }}", "1,250.50 2026-11-27 09:30")]
    [InlineData("{{ (lines | count) > 1 }}", "true")]
    [InlineData("@{{ raw }} @@if ada@example.com {{-- note --}}", "{{ raw }} @if ada@example.com ")]
    [InlineData("@verbatim {{ x }} @endverbatim", " {{ x }} ")]
    public void Renders_values_operators_and_filters(string template, string expected)
    {
        var culture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        try { Assert.Equal(expected, Render(template)); }
        finally { CultureInfo.CurrentCulture = culture; }
    }

    [Fact]
    public void Conditions_and_loops()
    {
        var template = """
            Order {{ number }}
            @if (status == 'Pending')
            Waiting for payment.
            @elseif (total > 1000)
            Paid, thank you!
            @else
            Paid.
            @endif
            @foreach (var line in lines)
            {{ Loop.Iteration }}/{{ Loop.Count }} {{ line.Product }} x{{ line.Quantity }}@if (Loop.Last) (last)@endif
            @endforeach
            @forelse (var tag in meta.Missing ?? tags)
            #{{ tag }}
            @empty
            no tags
            @endforelse
            @unless (notes)
            No notes.
            @endunless
            """;
        Assert.Throws<BladeTemplateException>(() => Render(template));   // meta.Missing: unknown key

        var fixedTemplate = template.Replace("meta.Missing ?? tags", "tags");
        Assert.Equal("""
            Order INV-7
            Paid, thank you!
            1/2 Pen x2
            2/2 Book x1 (last)
            #new
            #vip
            No notes.

            """.ReplaceLineEndings("\n"), BladeTemplate.Compile(fixedTemplate).RenderText(Order));
    }

    [Fact]
    public void Break_continue_forelse_empty_and_nested_loops()
    {
        Assert.Equal("1 3 ", Render("@foreach (var n in nums)@continue(n == 2)@break(n == 4){{ n }} @endforeach", new { nums = new[] { 1, 2, 3, 4, 5 } }));
        Assert.Equal("none", Render("@forelse (var n in nums){{ n }}@empty\nnone\n@endforelse", new { nums = Array.Empty<int>() }).Trim());
        Assert.Equal("1a 1b \n2a 2b \n", Render("@foreach (var i in outer)@foreach (var j in inner){{ Loop.Parent.Iteration }}{{ j }} @endforeach\n@endforeach",
            new { outer = new[] { 1, 2 }, inner = new[] { "a", "b" } }));
        Assert.Equal("[set][empty]", Render("@isset(x)[set]@endisset @isset(z)[z]@endisset @empty(y)[empty]@endempty", new { x = 1, y = "", z = (string?)null }).Replace(" ", ""));
    }

    [Fact]
    public void Text_rendering_does_not_encode_and_html_rendering_does()
    {
        var template = BladeTemplate.Compile("Hello {{ name }}");
        Assert.Equal("Hello Tom & Jerry", template.RenderText(new { name = "Tom & Jerry" }));
        Assert.Equal("Hello Tom &amp; Jerry", template.Render(new { name = "Tom & Jerry" }));
        Assert.Equal("a &lt;b&gt;<br>\nc", BladeTemplate.Compile("{{ s | nl2br }}").Render(new { s = "a <b>\nc" }));
    }

    [Fact]
    public void Data_can_be_a_dictionary_or_json()
    {
        var dictionary = new Dictionary<string, object?> { ["user"] = new Dictionary<string, object?> { ["name"] = "Ada" } };
        Assert.Equal("Ada", Render("{{ user.name }}", dictionary));

        var json = JsonSerializer.Deserialize<JsonElement>("""{ "user": { "name": "Ada", "roles": ["admin", "dev"], "age": 36, "active": true } }""");
        Assert.Equal("Ada admin,dev 37  yes ", Render("{{ user.Name }} {{ user.roles | join(',') }} {{ user.age + 1 }} @if (user.active) yes @endif", json));
    }

    [Fact]
    public void Custom_filters()
    {
        BladeTemplate.Filter("money", (value, args) => $"{args.FirstOrDefault() ?? "$"}{value:0.00}");
        BladeTemplate.Filter("badge", (value, _) => new HtmlString($"<b>{value}</b>"));
        Assert.Equal("Rp1250.50 <b>INV-7</b>", Render("{{ total | money('Rp') }} {{ number | badge }}"));
    }

    [Theory]
    [InlineData("{{ customer.Greet() }}", "Method calls are not allowed in templates (\"Greet(...)\"). Use a filter or pass the value in the data.")]
    [InlineData("{{ upper(number) }}", "Function calls are not allowed in templates (\"upper(...)\"). Use a filter: value | upper.")]
    [InlineData("{{ new Customer() }}", "\"new\" is not allowed in templates.")]
    [InlineData("{{ typeof(string) }}", "\"typeof\" is not allowed in templates.")]
    [InlineData("@csharp System.IO.File.Delete(\"x\") @endcsharp", "@csharp is not available in string templates.")]
    [InlineData("@php system('ls') @endphp", "@php is not available in string templates.")]
    [InlineData("@include('x')", "@include is not available in string templates.")]
    [InlineData("@if (a)\nx", "@if is never closed (expected @endif).")]
    [InlineData("x\n@endforeach", "@endforeach without an open @foreach.")]
    [InlineData("@foreach ($items as $item)@endforeach", "@foreach needs \"item in items\". Write @foreach (var item in items).")]
    [InlineData("{{ a + }}", "Expected a value.")]
    [InlineData("@if (a) yes@endif", "@if is never closed (expected @endif). Note: an @ right after a letter or digit is text, so put a space or line break before @endif.")]
    [InlineData("{{ a b }}", "Unexpected \"b\".")]
    public void Unsafe_or_invalid_templates_fail_to_compile(string template, string reason)
    {
        var e = Assert.Throws<BladeTemplateException>(() => BladeTemplate.Compile(template));
        Assert.Equal(reason, e.Reason);
    }

    [Theory]
    [InlineData("{{ customer.Password }}", "Customer has no property \"Password\".")]    // [Hidden] stays hidden
    [InlineData("{{ customer.Kind }}", "\"Kind\" cannot be used in a template.")]
    [InlineData("{{ missing }}", "Unknown variable \"missing\".")]
    [InlineData("{{ customer.Nmae }}", "Customer has no property \"Nmae\".")]
    [InlineData("\n\n{{ total / 0 }}", "Division by zero.")]
    [InlineData("{{ number | shout }}", "Unknown filter \"shout\".")]
    [InlineData("@foreach (var c in number)@endforeach", "@foreach needs a list, but got text.")]
    public void Rendering_errors_name_the_problem_and_line(string template, string reason)
    {
        var e = Assert.Throws<BladeTemplateException>(() => Render(template));
        Assert.Equal(reason, e.Reason);
        Assert.Equal(template.Count(ch => ch == '\n') + 1, e.Line);
    }

    [Fact]
    public void Mail_messages_render_templates()
    {
        var message = new MailMessage().Template("<p>Hi {{ customer.Name }}</p>", Order, subject: "Order {{ number }} for {{ customer.Name }}");
        Assert.Equal("<p>Hi Ada &lt;Lovelace&gt;</p>", message.HtmlBody);
        Assert.Equal("Order INV-7 for Ada <Lovelace>", message.SubjectText);
    }

    // A stack overflow ends the process, so every way to nest must stop with an ordinary error first.
    [Fact]
    public void Deeply_nested_templates_fail_instead_of_overflowing_the_stack()
    {
        const int n = 20_000;
        static string Repeat(string s) => string.Concat(Enumerable.Repeat(s, n));
        string[] sources =
        [
            "{{ " + Repeat("(") + "1" + Repeat(")") + " }}",
            "{{ " + Repeat("!") + "x }}",
            "{{ " + Repeat("not ") + "x }}",
            "{{ " + Repeat("- ") + "1 }}",
            "{{ " + Repeat("x[") + "0" + Repeat("]") + " }}",
            "{{ " + Repeat("x ? ") + "1" + Repeat(" : 2") + " }}",
            "{{ " + Repeat("x ? 1 : ") + "2 }}",
            "{{ " + Repeat("x | default(") + "1" + Repeat(")") + " }}",
            "{{ 1" + Repeat(" + 1") + " }}",
            "{{ x" + Repeat(".y") + " }}",
            "{{ x" + Repeat(" | trim") + " }}",
            Repeat("@if (x)\n") + Repeat("@endif\n"),
            Repeat("@foreach (i in x)\n") + Repeat("@endforeach\n"),
        ];
        foreach (var source in sources) Assert.Throws<BladeTemplateException>(() => BladeTemplate.Compile(source));
    }

    [Fact]
    public void Ordinary_nesting_still_works()
    {
        Assert.Equal("1", BladeTemplate.Compile("{{ " + new string('(', 50) + "1" + new string(')', 50) + " }}").Render());
        Assert.Equal("200", BladeTemplate.Compile("{{ 1" + string.Concat(Enumerable.Repeat(" + 1", 199)) + " }}").Render());
    }

    [Fact]
    public void A_template_cannot_produce_unlimited_text_or_run_forever()
    {
        Assert.Equal(1.ToString("N28"), BladeTemplate.Compile("{{ 1 | number(300000000) }}").RenderText());
        Assert.Equal("1", BladeTemplate.Compile("{{ 1 | number(-5) }}").RenderText());

        var data = new { xs = Enumerable.Range(0, 1000).ToArray() };
        // Joining with a separator that is itself joined multiplies the length each time.
        var text = Assert.Throws<BladeTemplateException>(() =>
            BladeTemplate.Compile("{{ xs | join((xs | join((xs | join((xs | join)))))) }}").Render(data));
        Assert.Contains("too much text", text.Message);
        var loops = Assert.Throws<BladeTemplateException>(() => BladeTemplate.Compile(
            "@foreach (a in xs) @foreach (b in xs) @foreach (c in xs) @if (false) @endif @endforeach @endforeach @endforeach").Render(data));
        Assert.Contains("too long to render", loops.Message);
    }
}
