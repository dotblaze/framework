using System.Text.Json;
using DotBlaze.Support;
using static DotBlaze.Support.Functions;

namespace DotBlaze.Tests;

public class CollectionParityTest
{
    static Collection<T> C<T>(IEnumerable<T> values, bool lazy) => lazy ? new LazyCollection<T>(values) : new Collection<T>(values);
    record Product(int Id, string Brand, int Price, string[] Roles);
    static readonly Product[] Products =
    [
        new(1, "A", 10, ["admin", "editor"]),
        new(2, "B", 20, ["editor"]),
        new(3, "A", 30, ["admin"]),
    ];

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Keys_survive_filter_map_slice_sort_and_serialization(bool lazy)
    {
        var source = C(new[] { 1, 2, 3, 4 }, lazy);
        Assert.Equal("""{"2":30,"3":40}""", source.Filter(v => v > 2).Map(v => v * 10).ToJson());
        Assert.Equal("[30,40]", source.Filter(v => v > 2).Map(v => v * 10).Values().ToJson());
        Assert.Equal("""{"2":3,"3":4}""", source.Take(-2).ToJson());
        Assert.Equal("""{"1":2,"2":3}""", source.Slice(1, -1).ToJson());
        Assert.Equal(lazy ? "[]" : """{"2":3,"3":4}""", source.Skip(-2).ToJson());
        Assert.Equal("""{"3":4,"2":3,"1":2,"0":1}""", source.Reverse().ToJson());
        Assert.Equal(source.Take(-2).ToJson(), JsonSerializer.Serialize(source.Take(-2)));
        Assert.Equal("[1,2,3,4]", source.ToJson());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Empty_scalar_results_are_null_even_for_value_types_and_fallbacks_are_lazy(bool lazy)
    {
        var empty = C(Array.Empty<int>(), lazy);
        Assert.Null((object?)empty.First());
        Assert.Null((object?)empty.Last());
        Assert.Null((object?)empty.Avg());
        Assert.Null((object?)empty.Min());
        Assert.Null(empty.Median());
        Assert.Null(empty.Mode());
        Assert.Null(empty.Percentage(_ => true));
        Assert.True(empty.Every(_ => false));
        Assert.False(empty.HasSole());
        Assert.False(empty.HasMany());
        Assert.Throws<ItemNotFoundException>(() => empty.FirstOrFail());
        Assert.Throws<ItemNotFoundException>(() => empty.Sole());
        var called = 0;
        Func<int> fallback = () => { called++; return 99; };
        var values = C(new[] { 1, 2, 3 }, lazy);
        Assert.Equal(1, (int)values.First(fallback: fallback));
        Assert.Equal(99, (int)values.First(v => v > 9, fallback));
        Assert.Equal(99, (int)values.Get("missing", fallback));
        Assert.Equal(2, called);
        Assert.Equal(20, (int)C<object?>([new { Other = 1 }, new { Price = 20 }], lazy).Value("Price"));
        Assert.Throws<MultipleItemsFoundException>(() => values.Sole());
        Assert.Equal(2, values.Sole(v => v == 2));
        Assert.True(values.HasSole(v => v == 2));
        Assert.True(values.HasMany());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Loose_and_strict_comparisons_and_php_truthiness_are_distinct(bool lazy)
    {
        var values = C<object?>([1, "1", 1L, 2], lazy);
        Assert.Equal("[1,2]", values.Unique().Values().ToJson());
        Assert.Equal("""[1,"1",2]""", values.UniqueStrict().Values().ToJson());
        Assert.Equal("""{"1":"1","2":1}""", values.Duplicates().ToJson());
        Assert.Equal("""{"2":1}""", values.DuplicatesStrict().ToJson());
        Assert.True(C(new[] { 4 }, lazy).Contains("4"));
        Assert.False(C(new[] { 4 }, lazy).ContainsStrict("4"));
        Assert.True(C(new[] { 4 }, lazy).DoesntContainStrict("4"));
        Assert.True(C(new[] { 4 }, lazy).ContainsStrict(v => v > 3));
        Assert.Equal("[1,2]", C<object?>([null, false, 0, "0", "", Array.Empty<int>(), 1, 2], lazy).Filter().Values().ToJson());
        Assert.Equal("[1]", C<object?>([null, 1], lazy).Reject((object?)null).Values().ToJson());
        Assert.Equal(0, (int)values.Search(1));
        Assert.False((bool)values.Search(9));
        Assert.Null((object?)values.Before(1));
        Assert.Equal("1", (string)values.After(1)!);
        Assert.Null((object?)values.After(2));
        Assert.True(C<object?>([0], lazy).Contains(false));
        Assert.False(C<object?>([0], lazy).Contains("not-numeric"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Field_predicates_nested_paths_keyed_pluck_and_keyby_chain(bool lazy)
    {
        var products = C(Products, lazy);
        Assert.Equal("[2,3]", products.Where("Price", ">=", 20).Pluck("Id").ToJson());
        Assert.Equal("[2]", products.WhereBetween("Price", 15, 25).Pluck("Id").ToJson());
        Assert.Equal("[2]", products.WhereBetween("Price", new[] { 15, 25 }).Pluck("Id").ToJson());
        Assert.Equal("[1,3]", products.WhereNotBetween("Price", 15, 25).Pluck("Id").ToJson());
        Assert.Equal("[1,3]", products.WhereIn("Brand", new[] { "A" }).Pluck("Id").ToJson());
        Assert.Equal("[2]", products.WhereNotIn("Brand", new[] { "A" }).Pluck("Id").ToJson());
        Assert.Equal(2, ((Product)products.FirstWhere("Price", ">=", 20)!).Id);
        Assert.Equal("""{"A":30,"B":20}""", products.Pluck("Price", "Brand").ToJson());
        Assert.Equal("""{"A":3,"B":2}""", products.KeyBy("Brand").Map(p => p.Id).ToJson());
        Assert.Equal("""["admin","editor","admin"]""", products.Pluck("Roles.0").ToJson());
        Assert.Equal("[1,2,3]", products.Ensure(typeof(Product)).Pluck(p => p.Id).ToJson());
        Assert.Throws<InvalidOperationException>(() => products.Ensure(typeof(string)));
        var nested = Collect(new[] { new { User = Collect(new Dictionary<string, int> { ["id"] = 4 }) } });
        Assert.Equal("[4]", nested.Pluck("User.id").ToJson());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Grouping_supports_multiple_memberships_preserved_keys_and_multiple_levels(bool lazy)
    {
        var products = C(Products, lazy);
        Assert.Equal("""{"A":[1,3],"B":[2]}""", products.GroupBy("Brand").Map(g => g.Pluck("Id")).ToJson());
        var grouped = products.GroupBy(p => p.Roles, preserveKeys: true).Collect();
        Assert.Equal([0, 2], grouped["admin"].Keys().Cast<int>());
        Assert.Equal([0, 1], grouped["editor"].Keys().Cast<int>());
        var levels = products.GroupBy(new object[] { "Brand", (Func<Product, object?>)(p => p.Roles) }, preserveKeys: true);
        Assert.Equal(30, DataGet<int>(levels, "A.admin.2.Price"));
        Assert.Equal(20, DataGet<int>(levels, "B.editor.1.Price"));
        Assert.Equal("""{"A":[10,30],"B":[20]}""",
            products.MapToGroups(p => new Dictionary<string, int> { [p.Brand] = p.Price }).ToJson());
        Assert.Equal("""{"A":30,"B":20}""",
            products.MapWithKeys(p => new Dictionary<string, int> { [p.Brand] = p.Price }).ToJson());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Chunking_windows_and_splits_follow_laravel_boundaries(bool lazy)
    {
        var values = C(new[] { 1, 2, 3, 4, 5 }, lazy);
        Assert.Equal("[[1,2],[3,4],[5]]", values.Chunk(2, false).ToJson());
        Assert.Equal("""[[1,2],{"2":3,"3":4},{"4":5}]""", values.Chunk(2).ToJson());
        Assert.Empty(values.Chunk(0));
        Assert.Equal("[[1,2],[2,3],[3,4],[4,5]]", values.Sliding().Map(c => c.Values()).ToJson());
        Assert.Equal("[[1,2],[4,5]]", values.Sliding(2, 3).Map(c => c.Values()).ToJson());
        Assert.Equal("[[1,2],[3,4],[5]]", values.Split(3).ToJson());
        Assert.Equal("[[1,2,3],[4,5]]", values.SplitIn(2).Map(c => c.Values()).ToJson());
        Assert.Equal("[1,3,5]", values.Nth(2).ToJson());
        Assert.Equal("[2,4]", values.Nth(2, 1).ToJson());
        Assert.Equal("[[1,1],[2,2],[1]]", C(new[] { 1, 1, 2, 2, 1 }, lazy).ChunkBy(v => v).Map(c => c.Values()).ToJson());
        Assert.Equal("""[[1,"1"],[2]]""", C<object?>([1, "1", 2], lazy).ChunkBy(v => v).Map(c => c.Values()).ToJson());
        Assert.Equal("[3,4]", values.ForPage(2, 2).Values().ToJson());
        Assert.Throws<ArgumentOutOfRangeException>(() => values.Sliding(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => values.Split(0));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Transformations_flatten_merge_collapse_and_project_without_losing_named_keys(bool lazy)
    {
        var nested = C<object?>([new[] { 1, 2 }, new object[] { new[] { 3, 4 } }], lazy);
        Assert.Equal("[1,2,3,4]", nested.Flatten().ToJson());
        Assert.Equal("[1,2,[3,4]]", nested.Flatten(1).ToJson());
        var dictionaries = C(new[] { new Dictionary<string, int> { ["a"] = 1 }, new Dictionary<string, int> { ["b"] = 2, ["a"] = 3 } }, lazy);
        Assert.Equal(lazy ? "[1,2,3]" : """{"a":3,"b":2}""", dictionaries.Collapse().ToJson());
        Assert.Equal("""{"a":3,"b":2}""", dictionaries.CollapseWithKeys().ToJson());
        Assert.Equal("[1,2,2,3]", C(new[] { 1, 2 }, lazy).FlatMap(v => new[] { v, v + 1 }).ToJson());
        Assert.Equal(lazy ? "[1,2]" : """{"a":2}""", C(new[] { 1, 2 }, lazy).FlatMap(v => (IDictionary<string, int>)new Dictionary<string, int> { ["a"] = v }).ToJson());
        Assert.Equal("[[1,10],[2,20],[null,30]]", C(new[] { 1, 2 }, lazy).Zip(new[] { 10, 20, 30 }).ToJson());
        Assert.Equal("""[[1,"a"],[1,"b"],[2,"a"],[2,"b"]]""", C(new[] { 1, 2 }, lazy).CrossJoin(new[] { "a", "b" }).ToJson());
        Assert.Equal("[1,2,1,2]", C(new[] { 1, 2 }, lazy).Multiply(2).ToJson());
        Assert.Equal("[0,0,1,2]", C(new[] { 1, 2 }, lazy).Pad(-4, 0).ToJson());
        Assert.Equal("""[{"Id":1},{"Id":2},{"Id":3}]""", C(Products, lazy).Select("Id").ToJson());
        Assert.Equal("[3,7]", C(new[] { new[] { 1, 2 }, new[] { 3, 4 } }, lazy).MapSpread<int, int, int>((a, b) => a + b).ToJson());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Set_operations_preserve_duplicates_and_keys_and_union_is_key_based(bool lazy)
    {
        var source = C(new[] { 1, 1, 2, 3 }, lazy);
        Assert.Equal("[1,1,3]", source.Diff(new[] { 2 }).Values().ToJson());
        Assert.Equal("[1,1]", source.Intersect(new[] { 1 }).Values().ToJson());
        Assert.Equal("[1,1,2,3,8,9]", source.Merge(new[] { 8, 9 }).ToJson());
        Assert.Equal("[8,9,2,3]", source.Replace(new[] { 8, 9 }).ToJson());
        Assert.Equal("[1,1,2,3,10]", source.Union(new[] { 8, 9, 8, 9, 10 }).ToJson());
        Assert.Equal("""{"1":1,"3":3}""", source.Only(1, 3).ToJson());
        Assert.Equal("""{"1":1,"3":3}""", source.Only(new[] { 1, 3 }).ToJson());
        Assert.True(source.Has(new[] { 1, 3 }));
        Assert.False(source.Has(new[] { 1, 9 }));
        Assert.Equal("""{"0":1,"2":2}""", source.Except(1, 3).ToJson());
        var named = Collect(new Dictionary<string, int> { ["a"] = 1, ["b"] = 2 });
        Assert.Equal("""{"a":3,"b":2,"c":4}""", named.Merge(new Dictionary<string, int> { ["a"] = 3, ["c"] = 4 }).ToJson());
        Assert.Equal("""{"a":1}""", named.DiffAssoc(Collect(new Dictionary<string, int> { ["a"] = 3, ["b"] = 2 })).ToJson());
        Assert.Equal("""{"a":1}""", named.DiffKeys(Collect(new Dictionary<string, int> { ["b"] = 8 })).ToJson());
        Assert.Equal("""{"a":1}""", named.IntersectByKeys(Collect(new Dictionary<string, int> { ["a"] = 8 })).ToJson());
        Assert.Equal("""{"a":[1,2],"b":3}""", Collect(new Dictionary<string, object?> { ["a"] = 1 }).MergeRecursive(new Dictionary<string, object?> { ["a"] = 2, ["b"] = 3 }).ToJson());
        Assert.Equal("""{"x":{"a":2,"b":3}}""", Collection.FromJson("""{"x":{"a":1,"b":3}}""").ReplaceRecursive(Collection.FromJson("""{"x":{"a":2}}""")).ToJson());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Statistics_and_reductions_have_laravel_empty_and_null_rules(bool lazy)
    {
        var values = C<object?>([null, 1, 2, 3, 4], lazy);
        Assert.Equal(10m, values.Sum());
        Assert.Equal(2.5m, values.Avg());
        Assert.Equal(2.5m, values.Median());
        Assert.Equal(1, (int)values.Min());
        Assert.Equal(4, (int)values.Max());
        Assert.Equal(40m, values.Percentage(v => v is int n && n > 2));
        Assert.Equal("""{"A":2,"B":1}""", C(Products, lazy).CountBy("Brand").ToJson());
        Assert.Equal(["A"], C(Products, lazy).Mode("Brand"));
        Assert.Equal(60m, C(Products, lazy).Sum("Price"));
        Assert.Equal(6, C(new[] { 1, 2, 3 }, lazy).Reduce((sum, v) => sum + v, 0));
        var list = C(new[] { 1, 2, 3 }, lazy).ReduceInto(new List<int>(), (result, v) => result.Add(v * 2));
        Assert.Equal([2, 4, 6], list);
        Assert.Equal(6, C(new[] { 1, 2, 3 }, lazy).ReduceInto(0, (ref int sum, int value, object key) => sum += value));
        Assert.Equal(new object?[] { 6, 3 }, C(new[] { 1, 2, 3 }, lazy).ReduceSpread((state, v, _) => [(int)state[0]! + v, (int)state[1]! + 1], 0, 0));
        Assert.Equal("A, B and A", C(Products, lazy).Pluck("Brand").Join(", ", " and "));
        Assert.Equal("A/B/A", C(Products, lazy).Implode("Brand", "/"));
    }

    [Fact]
    public void Mutators_change_only_the_original_and_keep_php_numeric_index_rules()
    {
        var values = Collect(new[] { 10, 20, 30 });
        values.Forget(2).Push(40);
        Assert.Equal("""{"0":10,"1":20,"3":40}""", values.ToJson());
        Assert.Equal(40, (int)values.Pop());
        Assert.Equal(10, (int)values.Shift());
        Assert.Equal("[20]", values.ToJson());
        values.Prepend(10).Push(30, 40);
        Assert.Equal("[30,40]", ((Collection<int>)values.Splice(2)).ToJson());
        Assert.Equal("[10,20]", values.ToJson());
        values.Transform(v => v + 1);
        Assert.Equal("[11,21]", values.ToJson());
        Assert.Equal("[21,11]", ((Collection<int>)values.Pop(2)!).ToJson());
        Assert.Empty(values);
        Assert.Null((object?)values.Pop());
        Assert.Throws<ArgumentOutOfRangeException>(() => values.Shift(-1));
        var named = Collect(new Dictionary<string, int> { ["a"] = 1, ["b"] = 2 });
        named.Prepend(3, "b");
        Assert.Equal("""{"b":3,"a":1}""", named.ToJson());
        Assert.Equal(3, (int)named.Pull("b"));
        Assert.False(named.Has("b"));
        DataSet(named, "a", 7);
        Assert.Equal(7, named["a"]);
        DataForget(named, "a");
        Assert.Empty(named);
    }

    [Fact]
    public void Callbacks_conditionals_macros_and_higher_order_messages_work()
    {
        var values = Collect(new[] { 1, 2, 3 });
        var visited = new List<int>();
        values.Each(v => { visited.Add(v); return v < 2; });
        Assert.Equal([1, 2], visited);
        values.Tap(c => Assert.Same(values, c));
        Assert.Equal("[1,2,3]", values.ToJson());
        Assert.Equal("[1,2]", Collect(new[] { 1 }).Tap(c => c.Push(2)).ToJson());
        Assert.Equal("[1,2]", values.When(true, c => c.Take(2)).ToJson());
        Assert.Equal("[1,2,3]", values.Unless(true, c => c.Take(1)).ToJson());
        Assert.Same(values, (object?)values.When(false, c => c.Sum()));
        Assert.Equal(6m, values.Pipe(c => c.Sum()));
        Assert.Equal(12m, values.PipeThrough(v => ((Collection<int>)v!).Sum(), v => (decimal)v! * 2));
        var output = new StringWriter();
        Assert.Same(values, values.Dump(output));
        Assert.Throws<CollectionDumpException>(() => values.Dd(output));

        Collection<string>.Macro("Shout", (c, args) => c.Map(v => v.ToUpperInvariant() + args[0]));
        try
        {
            dynamic words = new LazyCollection<string>(new[] { "hi", "there" });
            var shouted = (Collection<string>)words.Shout("!");
            Assert.IsType<LazyCollection<string>>(shouted);
            Assert.Equal("""["HI!","THERE!"]""", shouted.ToJson());
        }
        finally { Collection<string>.FlushMacros(); }
        var products = Collect(Products);
        Assert.Equal("""["A","B","A"]""", ((Collection<object?>)products.Higher.Map.Brand).ToJson());
        Assert.Equal(60m, (decimal)products.Higher.Sum.Price);
    }

    [Fact]
    public void Factories_json_and_dot_roundtrip_preserve_associative_keys()
    {
        Assert.Equal("[1,2,3]", Collection.Range(1, 3).ToJson());
        Assert.Equal("[5,3,1]", Collection.Range(5, 1, 2).ToJson());
        Assert.Equal("[2,4,6]", Collection.Times(3, n => n * 2).ToJson());
        Assert.Equal("[]", Collection.Wrap(null).ToJson());
        Assert.Equal("[1]", Collection.FromJson("1").ToJson());
        Assert.Equal("""["hello"]""", Collection.Wrap("hello").ToJson());
        var collection = Collection.FromJson("""{"name":"Blog","meta":{"enabled":true},"items":[1,2]}""");
        Assert.Equal(collection.ToJson(), collection.Dot().Undot().ToJson());
        var keyed = Collect(new Dictionary<object, string> { ["1"] = "first", [1] = "last", ["01"] = "leading" });
        Assert.Equal("""{"1":"last","01":"leading"}""", keyed.ToJson());
        Assert.Equal("""{"first":"name","last":"role"}""",
            Collect(new Dictionary<string, string> { ["name"] = "first", ["role"] = "last" }).Flip().ToJson());
        Assert.Equal("""{"name":"A","age":"20"}""", Collect(new[] { "name", "age" }).Combine(new[] { "A", "20" }).ToJson());
        Assert.Equal("""{"01":"leading"}""", Collect(new Dictionary<object, string> { ["01"] = "leading" })
            .DiffKeys(Collect(new Dictionary<object, string> { [1] = "integer" })).ToJson());
    }

    [Fact]
    public void Model_collection_serialization_honors_hidden_and_explicitly_visible_fields()
    {
        var model = new Author { Name = "Collection author", Password = "never-emit-this" };
        var collection = Collect(new[] { model });
        Assert.DoesNotContain("never-emit-this", collection.ToJson());
        Assert.DoesNotContain("never-emit-this", collection.ToPrettyJson());
        Assert.DoesNotContain("never-emit-this", JsonSerializer.Serialize(collection));
        Assert.DoesNotContain("never-emit-this", JsonSerializer.Serialize(collection.ToArray()));
        Assert.DoesNotContain("never-emit-this", Collect((object)model).ToJson());
        Assert.Contains("Collection author", collection.ToJson());
        model.MakeVisible("Password");
        Assert.Contains("never-emit-this", collection.ToJson());
    }
}

public class LazyCollectionParityTest
{
    [Fact]
    public void Streaming_is_deferred_bounded_replayable_and_disposes_on_short_circuit()
    {
        var reads = 0;
        var closed = 0;
        IEnumerable<int> Source()
        {
            try { for (var i = 1; ; i++) { reads++; yield return i; } }
            finally { closed++; }
        }
        var pipeline = new LazyCollection<int>(Source).Filter(v => v % 2 == 0).Map(v => v * 10).Take(2);
        Assert.Equal(0, reads);
        Assert.IsType<LazyCollection<int>>(pipeline);
        Assert.Equal("[20,40]", pipeline.Values().ToJson());
        Assert.Equal(4, reads);
        Assert.Equal(1, closed);
        Assert.Equal("[20,40]", pipeline.Values().ToJson());
        Assert.Equal(8, reads);
        Assert.Equal(2, closed);
        Assert.Equal("[1,2,3]", LazyCollection.Times().Concat(new long[] { 99 }).Take(3).ToJson());
        Assert.Equal("[1,1,2]", LazyCollection.Times(n => new[] { n, n }).Collapse().Take(3).ToJson());
        Assert.Equal("[1,2,3]", LazyCollection.Times().Tap(_ => { }).Take(3).ToJson());
        Assert.Equal("[1,2,3]", LazyCollection.Times().Pad(10, 0).Take(3).ToJson());
        Assert.Equal("""{"2":3}""", LazyCollection.Times().Only(2).ToJson());
        Assert.Equal("[9,2,3]", LazyCollection.Times().Replace(new long[] { 9 }).Take(3).ToJson());
        Assert.Equal("""{"1":1,"2":2}""", LazyCollection.Times().Combine(LazyCollection.Times()).Take(2).ToJson());
    }

    [Fact]
    public void Remember_shares_one_source_across_partial_interleaved_consumers_and_disposes()
    {
        var reads = 0;
        var closed = 0;
        IEnumerable<int> Source()
        {
            try { for (var i = 1; i <= 4; i++) { reads++; yield return i; } }
            finally { closed++; }
        }
        using var remembered = new LazyCollection<int>(Source).Remember();
        Assert.Equal("[1,2]", remembered.Take(2).ToJson());
        Assert.Equal(2, reads);
        Assert.Equal(0, closed);
        Assert.Equal("[1,2,3]", remembered.Take(3).ToJson());
        Assert.Equal(3, reads);
        Assert.Equal("[1,2,3,4]", remembered.ToJson());
        Assert.Equal(4, reads);
        Assert.Equal(1, closed);
        Assert.Equal("[1,2,3,4]", remembered.ToJson());
        using var partial = new LazyCollection<int>(Source).Remember();
        Assert.Equal(1, (int)partial.First());
        partial.Dispose();
        Assert.Equal(2, closed);
    }

    [Fact]
    public void Remember_replays_failure_without_restarting_or_leaking_the_iterator()
    {
        var calls = 0;
        var closed = 0;
        var failure = new InvalidOperationException("source failed");
        IEnumerable<int> Source()
        {
            try { calls++; yield return 1; throw failure; }
            finally { closed++; }
        }
        using var remembered = new LazyCollection<int>(Source).Remember();
        Assert.Same(failure, Assert.Throws<InvalidOperationException>(() => remembered.ToList()));
        Assert.Same(failure, Assert.Throws<InvalidOperationException>(() => remembered.ToList()));
        Assert.Equal(1, calls);
        Assert.Equal(1, closed);
    }

    [Fact]
    public void Lazy_side_effects_deadlines_and_eager_snapshots_use_the_application_clock()
    {
        using var clock = Date.Freeze(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
        var tapped = new List<int>();
        var timedOut = false;
        var source = new LazyCollection<int>(new[] { 1, 2, 3 })
            .TapEach(v => { tapped.Add(v); clock.Advance(TimeSpan.FromSeconds(1)); });
        var deadline = source.TakeUntilTimeout(Date.UtcNow.AddSeconds(2), (_, _) => timedOut = true);
        Assert.Empty(tapped);
        Assert.Equal("[1,2]", deadline.ToJson());
        Assert.True(timedOut);
        Assert.Equal([1, 2], tapped);
        Assert.Empty(source.TakeUntilTimeout(Date.UtcNow));
        var calls = 0;
        var eager = new LazyCollection<int>(() => new[] { ++calls }).Eager();
        Assert.Equal(1, calls);
        Assert.Equal("[1]", eager.ToJson());
        Assert.Equal("[1]", eager.ToJson());
        Assert.Throws<NotSupportedException>(() => eager.Push(2));
        Assert.Equal("[1]", eager.Throttle(0).ToJson());
        var heartbeats = 0;
        var paced = LazyCollection.Range(1, 4)
            .TapEach(_ => clock.Advance(TimeSpan.FromSeconds(1)))
            .WithHeartbeat(TimeSpan.FromSeconds(2), () => heartbeats++);
        Assert.Equal(0, heartbeats);
        Assert.Equal("[1,2,3,4]", paced.ToJson());
        Assert.Equal(2, heartbeats);
        var randomCalls = 0;
        var chosen = new LazyCollection<int>(new[] { 1, 2, 3 }).Random(c => { randomCalls++; return c.Count; });
        Assert.Equal(0, randomCalls);
        Assert.Equal("[1,2,3]", chosen.ToJson());
        Assert.Equal(1, randomCalls);
    }
}
