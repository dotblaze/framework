using DotBlaze.Build;

namespace DotBlaze.Tests;

public class BladeCompilerTest
{
    [Theory]
    [InlineData("😀\r\n  @endif", 6)]
    [InlineData("😀\n  @endif", 5)]
    [InlineData("<p>😀</p>\r\n{{ Model.Name", 11)]
    public void Editor_validation_reports_original_offsets(string source, int offset)
    {
        var error = BladeCompiler.Validate(source);
        Assert.NotNull(error);
        Assert.Equal(offset, error.Value.Start);
        Assert.Equal(1, error.Value.Length);
        Assert.Throws<BladeException>(() => Compile(source));
    }

    [Fact]
    public void Editor_validation_preserves_valid_template_compilation()
    {
        Assert.Null(BladeCompiler.Validate("@if (true)\r\n{{ Model.Name }}\r\n@endif"));
    }

    [Fact]
    public void Islands_extract_callbacks_and_keep_model_directives_outside_the_render_guard()
    {
        var razor = Compile("@model Counter\n<div>@island(name: 'stats', lazy: true)\n@placeholder<p>Loading</p>@endplaceholder\n{{ Model.Count }}\n@endisland</div>");
        Assert.StartsWith("@model Counter\n", razor);
        Assert.Contains("Blade.RegisterIsland(\"resources/views/test.blade.html#island-1\", null, __bladeIsland1", razor);
        Assert.Contains("name: \"stats\", lazy: true", razor);
        Assert.Contains("__bladeIsland1Placeholder() {<text><p>Loading</p></text>", razor);
        Assert.Contains("@if (!Blade.IslandRequest)", razor);
        Assert.Contains("await Blade.RenderIslands()", razor);
    }

    [Theory]
    [InlineData("@island x", "@island is never closed")]
    [InlineData("@endisland", "without an open @island")]
    [InlineData("@placeholder x @endplaceholder", "without an open @island")]
    [InlineData("@if(true) @island x @endisland @endif", "cannot be inside")]
    [InlineData("@foreach(var x in xs) @island x @endisland @endforeach", "cannot be inside")]
    [InlineData("@island @placeholder a @endplaceholder @placeholder b @endplaceholder @endisland", "only one @placeholder")]
    public void Invalid_island_structure_fails_compilation(string source, string message) =>
        Assert.Contains(message, Assert.Throws<BladeException>(() => Compile(source)).Message);

    // The "no layout" epilogue every view without @extends gets.
    const string NoLayout = "@{ Layout = null; }";

    static string Compile(string blade) => BladeCompiler.Compile(blade, "resources/views/test.blade.html");

    static string Body(string blade)
    {
        var razor = Compile(blade);
        Assert.EndsWith(NoLayout, razor);
        return razor[..^NoLayout.Length];
    }

    [Theory]
    [InlineData("<p>{{ Model.Name }}</p>", "<p>@(Model.Name)</p>")]
    [InlineData("{!! Model.Html !!}", "@(Blade.Raw(Model.Html))")]
    [InlineData("{{ new { a = 1 }.a }}", "@(new { a = 1 }.a)")]
    [InlineData("{{ \"}}\" }}", "@(\"}}\")")]
    [InlineData("{{ 'single' + 'c' }}", "@(\"single\" + 'c')")]
    [InlineData("a{{-- note --}}b", "ab")]
    [InlineData("@{{ vue }}", "{{ vue }}")]
    [InlineData("@@if", "@@if")]
    [InlineData("mail ada@example.com", "mail ada@@example.com")]
    [InlineData("<button @click=\"open = true\">", "<button @@click=\"open = true\">")]
    [InlineData("@csrf @method('PUT')", "@(Csrf()) @(Method(\"PUT\"))")]
    [InlineData("<input @checked(Model.On) @disabled(true)>", "<input checked=\"@(Model.On)\" disabled=\"@(true)\">")]
    [InlineData("<div @class('p-4', (\"font-bold\", on))>", "<div class=\"@(Blade.Class(\"p-4\", (\"font-bold\", on)))\">")]
    [InlineData("@json(Model)", "@(Blade.Json(Model))")]
    [InlineData("@lang('Posts')", "@(global::DotBlaze.Support.Functions.__(\"Posts\"))")]
    [InlineData("@csharp(var x = 1)", "@{ var x = 1; }")]
    [InlineData("@csharp var s = @\"a\"; @endcsharp", "@{ var s = @\"a\"; }")]
    [InlineData("@php(var x = 1)", "@{ var x = 1; }")]
    [InlineData("@php var s = @\"a\"; @endphp", "@{ var s = @\"a\"; }")]
    [InlineData("@verbatim {{ x }} @if @endverbatim", " {{ x }} @@if ")]
    [InlineData("@include('partials.nav')", "@(await Html.PartialAsync(\"partials/nav\"))")]
    [InlineData("@include('_Field', (\"A\", 1))", "@(await Html.PartialAsync(\"_Field\", (\"A\", 1)))")]
    [InlineData("@include('courier::mail.welcome')", "@(await Html.PartialAsync(\"courier::mail/welcome\"))")]
    [InlineData("@includeWhen(on, 'x')", "@if (on) {<text>@(await Html.PartialAsync(\"x\"))</text>}")]
    [InlineData("@stack('scripts')", "@(Blade.Stack(\"scripts\"))")]
    public void Translates_echoes_escapes_and_helpers(string blade, string razor) => Assert.Equal(razor, Body(blade));

    [Fact]
    public void Translates_control_structures_into_razor_blocks()
    {
        Assert.Equal("@if (a) {<text><b>A</b></text>} else if (b) {<text><b>B</b></text>} else {<text><b>C</b></text>}",
            Body("@if (a)<b>A</b>@elseif(b)<b>B</b>@else<b>C</b>@endif"));
        Assert.Equal("@if (!(a)) {<text><i>x</i></text>}", Body("@unless(a)<i>x</i>@endunless"));
        Assert.Equal("@foreach (var p in Blade.Each(Model.Posts)) {<text><i>x</i></text>}", Body("@foreach (var p in Model.Posts)<i>x</i>@endforeach"));
        Assert.Equal("@{ var __bladeEmpty1 = true; }@foreach (var p in Blade.Each(ps)) { __bladeEmpty1 = false; <text><i>x</i></text>}@if (__bladeEmpty1) {<text><i>none</i></text>}",
            Body("@forelse (var p in ps)<i>x</i>@empty<i>none</i>@endforelse"));
        Assert.Equal("@switch (n) {\n case 1: <text><i>1</i></text> break; default: <text><i>o</i></text> break; }",
            Body("@switch(n)\n @case(1)<i>1</i>@break @default<i>o</i>@endswitch"));
        Assert.Equal("@foreach (var message in Blade.ErrorFor(\"email\")) {<text>@(message)</text>}", Body("@error('email'){{ message }}@enderror"));
    }

    [Theory]
    [InlineData("<button @click=\"open = true\">", "<button &#64;click=\"open = true\">")]
    [InlineData("<b a='>' @click.away='x' @@keydown>", "<b a='>' &#64;click.away='x' &#64;keydown>")]
    [InlineData("<b a=\"{{ x[\"k\"] > 1 }}\" b={{ y > 1 }} @click>", "<b a=\"@(x[\"k\"] > 1)\" b=@(y > 1) &#64;click>")]
    [InlineData("<input @checked(a > b) @input=\"x\">", "<input checked=\"@(a > b)\" &#64;input=\"x\">")]
    [InlineData("@if (a < b) @click <i title=\"a @b\">@c</i>@endif", "@if (a < b) {<text> @@click <i title=\"a @@b\">@@c</i></text>}")]
    [InlineData("<!-- <b @a> --><script>x < y @b</script><b @c>", "<!-- <b @@a> --><script>x < y @@b</script><b &#64;c>")]
    [InlineData("@verbatim<b @click=\"{{ a }}\">@c</b>@endverbatim", "<b &#64;click=\"{{ a }}\">@@c</b>")]
    public void Attributes_starting_with_at_get_another_prefix_with_component_tags(string blade, string razor) =>
        Assert.Equal(razor + NoLayout, BladeCompiler.Compile(blade, "resources/views/test.blade.html", componentTags: true));

    [Theory]
    [InlineData("@addTagHelper *, DotBlaze", true)]
    [InlineData("@using X\r\n@addTagHelper \"*, DotBlaze\"\r\n", true)]
    [InlineData("@addTagHelper DotBlaze.ComponentTagHelper, DotBlaze", true)]
    [InlineData("@addTagHelper *, DotBlaze.Other", false)]
    [InlineData("@addTagHelper *, Microsoft.AspNetCore.Mvc.TagHelpers", false)]
    public void Component_tags_are_detected(string imports, bool enabled) => Assert.Equal(enabled, BladeCompiler.AddsComponentTags(imports));

    [Fact]
    public void Keeps_line_numbers()
    {
        var blade = "@if (a)\n  {{-- one\n  two --}}\n  {{ x }}\n@endif\n";
        Assert.Equal(blade.Split('\n').Length, Compile(blade).Split('\n').Length);
    }

    [Fact]
    public void Layouts_sections_and_yields()
    {
        var page = Compile("@extends('layouts.app')\n@section('title', 'Home')\n@section('content')\n<p>Hi</p>\n@endsection\n");
        Assert.Equal("@{ Layout = \"layouts/app\"; }\n@section title {@(\"Home\")}\n@section content {\n<p>Hi</p>\n}\n", page);

        var layout = Compile("<title>@yield('page-title', 'Default')</title>@section('sidebar')<i>Side</i>@show");
        Assert.Equal("<title>@(await Blade.Yield(\"page_title\", \"Default\"))</title>"
                     + "@if (Blade.HasSection(\"sidebar\")) {<text>@(await Blade.Yield(\"sidebar\"))</text>} else {<text><i>Side</i></text>}"
                     + NoLayout + "@{ Blade.AsLayout(); }", layout);
    }

    [Fact]
    public void Razor_directives_pass_through_at_the_start_of_a_line()
    {
        Assert.Equal("@model Post\n@using App.Models\n<p>@@model</p>", Body("@model Post\n@using App.Models\n<p>@model</p>"));
    }

    [Theory]
    [InlineData("@if (a)\nx", 1, "@if is never closed (expected @endif).")]
    [InlineData("@csharp\nvar x = 1;", 1, "@csharp is never closed (expected @endcsharp).")]
    [InlineData("x\n@endif", 2, "@endif without an open @if.")]
    [InlineData("@if (a)\n@foreach (var x in y)\n@endif", 3, "@endif found, but @foreach (line 2) is still open.")]
    [InlineData("@foreach ($users as $user)@endforeach", 1, "@foreach needs \"declaration in items\". Use C# syntax: @foreach (var user in users).")]
    [InlineData("@switch(a)\n<p>x</p>@endswitch", 2, "Only @case and @default may appear directly inside @switch.")]
    [InlineData("@break", 1, "@break outside a loop.")]
    [InlineData("@section(name)x@endsection", 1, "The section name must be a string literal, like \"scripts\".")]
    [InlineData("\n\n  {{ x", 3, "Unclosed echo: expected }}.")]
    [InlineData("@if", 1, "@if needs arguments: @if(...).")]
    [InlineData("@if (a)\nyes@endif", 1, "@if is never closed (expected @endif). Note: an @ right after a letter or digit is text, so put a space or line break before @endif.")]
    public void Reports_errors_with_line_numbers(string blade, int line, string message)
    {
        var e = Assert.Throws<BladeException>(() => Compile(blade));
        Assert.Equal(message, e.Message);
        Assert.Equal(line, e.Line);
    }

    [Fact]
    public void Unknown_directives_and_lone_at_signs_are_text()
    {
        Assert.Equal("@@media (x) { } @@ @@empty @@error", Body("@media (x) { } @ @empty @error"));
    }

    [Fact]
    public void Shared_blade_imports_compile_declarations_without_page_code()
    {
        const string imports = "{{-- shared imports --}}\n@using DotBlaze\n@inherits DotBlaze.DotBlazePage<TModel>\n@addTagHelper *, DotBlaze\n";
        var compiled = BladeCompiler.Compile(imports, "resources/views/_ViewImports.blade.html");
        Assert.Contains("@inherits DotBlaze.DotBlazePage<TModel>", compiled);
        Assert.DoesNotContain("Layout =", compiled);
        Assert.DoesNotContain("shared imports", compiled);
    }

    [Theory]
    [InlineData("layouts/app.blade.html", "layouts/app.blade.html")]
    [InlineData("layouts.app", "layouts/app")]
    [InlineData("/resources/views/x.blade.html", "/resources/views/x.blade.html")]
    [InlineData("courier::emails.welcome", "courier::emails/welcome")]
    public void Converts_view_names(string blade, string razor) => Assert.Equal(razor, BladeCompiler.BladeViewName(blade));
}
