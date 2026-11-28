using System.Collections;
using DotBlaze.Support;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using static DotBlaze.Support.Functions;

namespace DotBlaze.Tests;

public class StringHelpersTest
{
    [Theory]
    [InlineData("XMLHttpRequest", "xml_http_request", "xmlHttpRequest", "XmlHttpRequest", "Xml Http Request")]
    [InlineData("  hello-world_name  ", "hello_world_name", "helloWorldName", "HelloWorldName", "Hello World Name")]
    [InlineData("CaféCrème", "café_crème", "caféCrème", "CaféCrème", "Café Crème")]
    [InlineData("", "", "", "", "")]
    public void Case_conversion_handles_acronyms_separators_and_unicode(string input, string snake, string camel, string studly, string headline)
    {
        Assert.Equal(snake, Str.Snake(input));
        Assert.Equal(camel, Str.Camel(input));
        Assert.Equal(studly, Str.Studly(input));
        Assert.Equal(snake.Replace('_', '-'), Str.Kebab(input));
        Assert.Equal(headline, Str.Headline(input));
        Assert.Equal(snake, Str.Of(input).Snake().ToString());
        Assert.Equal(camel, Str.Of(input).Camel().ToString());
        Assert.Equal(studly, Str.Of(input).Studly().ToString());
        Assert.Equal(headline, Str.Of(input).Headline().ToString());
        Assert.Equal(snake.Replace('_', '-'), Str.Of(input).Kebab().ToString());
    }

    [Fact]
    public void Extraction_uses_ordinal_delimiters_and_laravel_between_boundaries()
    {
        Assert.Equal("a", Str.Before("a:b:c", ":"));
        Assert.Equal("b:c", Str.After("a:b:c", ":"));
        Assert.Equal("first][second", Str.Between("[first][second]", "[", "]"));
        Assert.Equal("first", Str.BetweenFirst("[first][second]", "[", "]"));
        foreach (var delimiter in new[] { "", "missing", "A" })
        {
            Assert.Equal("a:b", Str.Before("a:b", delimiter));
            Assert.Equal("a:b", Str.After("a:b", delimiter));
        }
        Assert.Equal("open", Str.Between("[open", "[", "]"));
        Assert.Equal("abc", Str.Between("abc", "", "c"));
        Assert.Equal("x", Str.Of("prefix[x]suffix").After("prefix").Before("suffix").Between("[", "]").ToString());
    }

    [Fact]
    public void Words_preserves_whitespace_and_only_appends_when_cut()
    {
        Assert.Equal("one  two...", Str.Words("one  two\nthree", 2));
        Assert.Equal("one  two\n", Str.Words("one  two\n", 2));
        Assert.Equal("...", Str.Words("one", 0));
        Assert.Equal(" \n", Str.Words(" \n", 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => Str.Words("one", -1));
        Assert.Equal("one!", Str.Of("one two").Words(1, "!").ToString());
    }

    [Fact]
    public void Mask_counts_graphemes_and_clips_ranges()
    {
        Assert.Equal("a**@example.test", Str.Mask("ali@example.test", "*", 1, 2));
        Assert.Equal("a**z", Str.Mask("a😀e\u0301z", "*", 1, 2));
        Assert.Equal("abc**", Str.Mask("abcde", "*", -2));
        Assert.Equal("**cde", Str.Mask("abcde", "*", -99, 2));
        Assert.Equal("abc", Str.Mask("abc", "*", 99));
        Assert.Equal("", Str.Mask("", "*", 0));
        Assert.Equal("abc", Str.Mask("abc", "", 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => Str.Mask("abc", "*", 0, -1));
        Assert.Equal("a**", Str.Of("abc").Mask("*", 1).ToString());
    }

    [Theory]
    [InlineData("category", "categories")]
    [InlineData("Category", "Categories")]
    [InlineData("CATEGORY", "CATEGORIES")]
    [InlineData("userCategory", "userCategories")]
    [InlineData("box", "boxes")]
    [InlineData("post", "posts")]
    [InlineData("", "")]
    public void Inflection_reuses_simple_rules_and_preserves_case(string singular, string plural)
    {
        Assert.Equal(plural, Str.Plural(singular));
        Assert.Equal(singular, Str.Singular(plural));
        Assert.Equal(singular, Str.Plural(singular, 1));
        Assert.Equal(plural, Str.Plural(singular, 0));
        Assert.Equal(singular, Str.Of(singular).Plural().Singular().ToString());
    }
}

public class ArrayAndDataHelpersTest
{
    public sealed class Person
    {
        public string? Name { get; set; }
        public int Age;
        public Dictionary<string, object?> Meta { get; } = [];
        public List<Person> Children { get; } = [];
        public Point Location { get; set; }
        public string ReadOnly => "fixed";
    }
    public struct Point
    {
        public Point() { X = 99; }
        public int X { get; set; }
    }

    [Fact]
    public void Key_checks_distinguish_null_and_missing_and_removal_is_nested()
    {
        var user = new Dictionary<string, object?> { ["name"] = "Ali", ["empty"] = null };
        var data = new Dictionary<string, object?> { ["user"] = user, ["active"] = true };
        Assert.True(Arr.Has(data, "user.name", "user.empty"));
        Assert.False(Arr.Has(data, "user.name", "missing"));
        Assert.False(Arr.Has(data));
        Assert.False(Arr.HasAny(data));
        Assert.True(Arr.HasAny(data, "missing", "user.empty"));
        Assert.False(Arr.HasAny(data, "user.name.child", "missing"));
        var subset = Arr.Except(data, "active", "missing");
        Assert.Equal(["user"], subset.Keys);
        Assert.True(data.ContainsKey("active"));
        Assert.Equal("Ali", Arr.Pull(data, "user.name", "fallback"));
        Assert.Equal("fallback", Arr.Pull(data, "user.name", "fallback"));
        Arr.Forget(data, "user.empty", "missing.deep", "active");
        Assert.Empty(user);
        Assert.False(Arr.Has(data, "active"));
    }

    [Fact]
    public void Flatten_discards_dictionary_keys_respects_depth_and_keeps_strings_and_nulls()
    {
        var nested = new object?[] { 1, new object?[] { 2, new[] { 3 } }, "abc", null };
        Assert.Equal(new object?[] { 1, 2, 3, "abc", null }, Arr.Flatten(nested));
        Assert.IsType<int[]>(Arr.Flatten(nested, 1)[2]);
        Assert.Equal(nested, Arr.Flatten(nested, 0));
        Assert.Equal(new object?[] { 1, 2 }, Arr.Flatten(new Dictionary<string, object?> { ["a"] = new[] { 1, 2 } }));
        Assert.Equal(new object?[] { "abc" }, Arr.Flatten("abc"));
        Assert.Throws<ArgumentOutOfRangeException>(() => Arr.Flatten(nested, -1));
    }

    [Fact]
    public void Get_and_Pluck_read_objects_dictionaries_sequences_nulls_and_nested_wildcards()
    {
        var people = new[] { new Person { Name = "Ali", Age = 20 }, new Person { Name = "Sari", Age = 30 } };
        people[0].Children.Add(new Person { Name = "A" });
        people[0].Children.Add(new Person { Name = "B" });
        people[1].Children.Add(new Person { Name = "C" });
        var data = new Dictionary<string, object?> { ["people"] = people, ["empty"] = null };
        Assert.Equal("Sari", DataGet(data, "people.1.Name"));
        Assert.Equal(20, DataGet<int>(data, "people.0.Age"));
        Assert.Equal("fallback", DataGet(data, "people.8.Name", "fallback"));
        Assert.Equal("fallback", DataGet(data, "people.-1.Name", "fallback"));
        Assert.Equal("fallback", DataGet(data, "people.0.Age", "fallback"));
        Assert.Null(DataGet(data, "empty", (object?)"fallback"));
        Assert.Same(data, DataGet(data, null));
        Assert.Equal(["Ali", "Sari"], Assert.IsType<List<object?>>(DataGet(data, "people.*.Name")));
        Assert.Equal(["A", "B", "C"], Assert.IsType<List<object?>>(DataGet(data, "people.*.Children.*.Name")));
        Assert.Equal(["Ali", "Sari"], Arr.Pluck(people, "Name"));
        Assert.Equal("Sari", DataGet(people.Where(p => p.Age > 0), "1.Name"));
        Assert.Equal(["Ali", "Sari"], Arr.Pluck(new Dictionary<string, Person> { ["a"] = people[0], ["b"] = people[1] }, "Name"));
        Assert.Equal(["Ali"], Assert.IsType<List<object?>>(DataGet(new Dictionary<string, string> { ["name"] = "Ali" }, "*")));
        Assert.Equal("Ali", DataGet(new Hashtable { ["name"] = "Ali" }, "name"));
    }

    [Fact]
    public void Set_and_forget_traverse_mixed_data_and_wildcards_without_losing_struct_updates()
    {
        var people = new List<Person> { new() { Name = "Ali" }, new() { Name = "Sari" } };
        var data = new Dictionary<string, object?> { ["people"] = people, ["nullable"] = null };
        DataSet(data, "settings.theme", "dark");
        DataSet(data, "nullable", "changed", overwrite: false);
        DataSet(data, "settings.theme", "light", overwrite: false);
        Assert.Null(data["nullable"]);
        Assert.Equal("dark", DataGet(data, "settings.theme"));
        DataSet(data, "people.*.Age", 42);
        DataSet(data, "people.*.Meta.locale", "id");
        DataSet(data, "people.0.Location.X", 7);
        Assert.Equal(7, people[0].Location.X);
        Assert.All(people, p => { Assert.Equal(42, p.Age); Assert.Equal("id", p.Meta["locale"]); });
        DataForget(data, "people.*.Name", "people.*.Meta.*", "people.0.Location.X", "missing.deep");
        Assert.All(people, p => { Assert.Null(p.Name); Assert.Empty(p.Meta); });
        Assert.Equal(0, people[0].Location.X);
        DataSet(data, "people.0.Location", new Point());
        DataForget(data, "people.0.Location");
        Assert.Equal(0, people[0].Location.X);
        DataForget(data, "people.0.Age");
        Assert.Equal(0, people[0].Age);
        DataForget(data, "people.*");
        Assert.Empty(people);
        var array = new[] { 1, 2 };
        DataForget(array, "*");
        Assert.Equal([0, 0], array);
        var typed = new Dictionary<string, int> { ["one"] = 1 };
        DataSet(typed, "one", 2);
        Assert.Equal(2, typed["one"]);
        DataForget(typed, "*");
        Assert.Empty(typed);
    }

    [Fact]
    public void Mutations_reject_readonly_members_bad_types_and_out_of_range_indices()
    {
        var person = new Person();
        Assert.Throws<InvalidOperationException>(() => DataSet(person, "ReadOnly", "changed"));
        Assert.Throws<InvalidOperationException>(() => DataForget(person, "ReadOnly"));
        Assert.Throws<ArgumentException>(() => DataSet(person, "Age", "not an integer"));
        Assert.Throws<ArgumentOutOfRangeException>(() => DataSet(new[] { 1 }, "1", 2));
        Assert.Throws<ArgumentException>(() => DataSet(new Point(), "X", 1));
        Assert.Throws<NotSupportedException>(() => DataSet(new Dictionary<string, object?>().AsReadOnly(), "name", "Ali"));
        Assert.Throws<ArgumentException>(() => DataSet(Enumerable.Range(0, 2).Select(_ => person), "*.Name", "Ali"));
    }
}

public class NumberHelpersTest
{
    [Fact]
    public void Formatting_uses_locale_and_percentage_points()
    {
        Assert.Equal("$1,234.50", Number.Currency(1234.5m, "en-US"));
        Assert.Contains("1.234,50", Number.Currency(1234.5m, "de-DE"));
        Assert.Equal("12.5%", Number.Percentage(12.5m, 1, "en-US"));
        Assert.StartsWith("12,5", Number.Percentage(12.5m, 1, "de_DE"));
        Assert.Throws<ArgumentOutOfRangeException>(() => Number.Percentage(1, -1));
    }

    [Theory]
    [InlineData(0, "0 B")]
    [InlineData(1023, "1023 B")]
    [InlineData(1024, "1 KB")]
    [InlineData(1536, "1.5 KB")]
    [InlineData(1048576, "1 MB")]
    public void File_sizes_use_1024(long bytes, string expected) => Assert.Equal(expected, Number.FileSize(bytes));

    [Fact]
    public void Abbreviations_handle_negatives_rounding_boundaries_and_precision()
    {
        Assert.Equal("1.2K", Number.Abbreviate(1200, locale: "en-US"));
        Assert.Equal("-1.2M", Number.Abbreviate(-1200000, locale: "en-US"));
        Assert.Equal("1M", Number.Abbreviate(999999, locale: "en-US"));
        Assert.Equal("1,23K", Number.Abbreviate(1234, 2, "de-DE"));
        Assert.Equal("0", Number.Abbreviate(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => Number.FileSize(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => Number.Abbreviate(1, 29));
    }
}

public class GeneralHelpersTest
{
    [Fact]
    public void Blank_and_filled_do_not_treat_zero_or_false_as_empty_and_dispose_iterators()
    {
        foreach (var value in new object?[] { null, "", " \t\n", Array.Empty<int>(), new Dictionary<string, int>() })
        {
            Assert.True(Blank(value));
            Assert.False(Filled(value));
        }
        foreach (var value in new object[] { 0, false, "0", new[] { 0 }, new object() }) Assert.True(Filled(value));
        var disposed = false;
        IEnumerable<int> Sequence()
        {
            try { yield return 1; }
            finally { disposed = true; }
        }
        Assert.False(Blank(Sequence()));
        Assert.True(disposed);
        var list = new List<int>();
        Assert.Same(list, Tap(list, x => x.Add(1)));
        Assert.Equal([1], list);
    }

    [Fact]
    public void Retry_counts_total_attempts_filters_errors_and_preserves_the_last_failure()
    {
        var attempts = 0;
        Assert.Equal("ok", Retry(3, () => ++attempts < 3 ? throw new IOException() : "ok"));
        Assert.Equal(3, attempts);
        var failure = new IOException("original");
        Func<int> fail = () => { attempts++; throw failure; };
        attempts = 0;
        Assert.Same(failure, Assert.Throws<IOException>(() => Retry(2, fail)));
        Assert.Equal(2, attempts);
        attempts = 0;
        Assert.Same(failure, Assert.Throws<IOException>(() => Retry(3, fail, when: _ => false)));
        Assert.Equal(1, attempts);
        Action cancelled = () => { attempts++; throw new OperationCanceledException(); };
        attempts = 0;
        Assert.Throws<OperationCanceledException>(() => Retry(3, cancelled));
        Assert.Equal(1, attempts);
        Assert.Throws<ArgumentOutOfRangeException>(() => Retry(0, fail));
        Assert.Throws<ArgumentOutOfRangeException>(() => Retry(1, fail, -1));
    }

    [Fact]
    public async Task Async_retry_awaits_failures_and_stops_on_cancellation_including_delay()
    {
        var attempts = 0;
        Assert.Equal(3, await Retry(3, async () =>
        {
            await Task.Yield();
            return ++attempts < 3 ? throw new IOException() : attempts;
        }));
        using var cancellation = new CancellationTokenSource();
        attempts = 0;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Retry(3, (Func<Task>)(() =>
        {
            attempts++;
            cancellation.Cancel();
            return Task.FromException(new IOException());
        }), sleepMilliseconds: 60_000, cancellationToken: cancellation.Token));
        Assert.Equal(1, attempts);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Retry(3, () => Task.FromResult(++attempts), cancellationToken: cancellation.Token));
        Assert.Equal(1, attempts);
        var failure = new IOException();
        await Assert.ThrowsAsync<IOException>(() => Retry(2, () => Task.FromException<int>(failure)));
    }

    [Fact]
    public async Task Once_is_concurrent_scoped_and_caches_nulls_tasks_and_exceptions()
    {
        var services = new ServiceCollection();
        var config = new ConfigurationBuilder().Build();
        services.AddSingleton<IConfiguration>(config);
        Application.AddCore(services, config, typeof(GeneralHelpersTest).Assembly, Path.GetTempPath());
        using var root = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        var calls = 0;
        await ServiceScope.Run(root, async () =>
        {
            var values = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => Task.Run(() =>
                Once("number", () => Interlocked.Increment(ref calls)))));
            Assert.All(values, value => Assert.Equal(1, value));
            Assert.Equal(1, Once("number", () => 99));
            Assert.Null(Once<string?>("nullable", () => null));
            Assert.Null(Once<string?>("nullable", () => "changed"));
            var task = Once("async", () => Task.FromResult(42));
            Assert.Same(task, Once("async", () => Task.FromResult(0)));
            Assert.Equal(42, await task);
            var error = new InvalidOperationException("original");
            Assert.Same(error, Assert.Throws<InvalidOperationException>(() => Once<int>("error", () => throw error)));
            Assert.Same(error, Assert.Throws<InvalidOperationException>(() => Once("error", () => 1)));
            await ServiceScope.Run(root, () =>
            {
                Assert.Equal(2, Once("number", () => Interlocked.Increment(ref calls)));
                return Task.CompletedTask;
            });
            Assert.Equal(1, Once("number", () => 99));
        });
        await ServiceScope.Run(root, () =>
        {
            Assert.Equal(3, Once("number", () => Interlocked.Increment(ref calls)));
            return Task.CompletedTask;
        });
        Assert.Throws<InvalidOperationException>(() => Once("outside", () => 0));
    }

    [Fact]
    public async Task Paths_use_host_roots_instead_of_the_process_working_directory()
    {
        var env = new WebEnvironment { ContentRootPath = Path.Combine(Path.GetTempPath(), "custom-root"), WebRootPath = Path.Combine(Path.GetTempPath(), "public-assets") };
        using var root = new ServiceCollection().AddSingleton<IHostEnvironment>(env).AddSingleton<IWebHostEnvironment>(env).BuildServiceProvider();
        await ServiceScope.Run(root, () =>
        {
            Assert.Equal(env.ContentRootPath, BasePath());
            Assert.Equal(Path.Combine(env.ContentRootPath, "config", "app.json"), BasePath(Path.Combine("config", "app.json")));
            Assert.Equal(Path.Combine(env.ContentRootPath, "app", "Models"), AppPath("Models"));
            Assert.Equal(Path.Combine(env.ContentRootPath, "storage", "logs"), StoragePath("logs"));
            Assert.Equal(Path.Combine(env.ContentRootPath, "resources", "views"), ResourcePath("views"));
            Assert.Equal(Path.Combine(env.WebRootPath, "build"), PublicPath("build"));
            env.WebRootPath = "";
            Assert.Equal(Path.Combine(env.ContentRootPath, "wwwroot"), PublicPath());
            return Task.CompletedTask;
        });
        using var console = new ServiceCollection().AddSingleton<IHostEnvironment>(env).BuildServiceProvider();
        await ServiceScope.Run(console, () =>
        {
            Assert.Equal(Path.Combine(env.ContentRootPath, "wwwroot"), PublicPath());
            return Task.CompletedTask;
        });
    }

    sealed class WebEnvironment : IWebHostEnvironment
    {
        public string ApplicationName { get; set; } = "Helpers";
        public string EnvironmentName { get; set; } = "Testing";
        public string ContentRootPath { get; set; } = "";
        public string WebRootPath { get; set; } = "";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
    }
}
