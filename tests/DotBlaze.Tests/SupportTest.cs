using DotBlaze.Support;
using static DotBlaze.Support.Functions;

namespace DotBlaze.Tests;

public class StrTest
{
    [Theory]
    [InlineData("Halo Dunia!", "halo-dunia")]
    [InlineData("  Café  Crème  ", "cafe-creme")]
    [InlineData("C# & .NET 10", "c-net-10")]
    public void Slug(string input, string expected) => Assert.Equal(expected, Str.Slug(input));

    [Fact]
    public void Limit_cuts_and_appends_end()
    {
        Assert.Equal("Halo...", Str.Limit("Halo dunia", 5));
        Assert.Equal("Halo", Str.Limit("Halo", 10));
    }

    [Fact]
    public void Random_has_requested_length_and_is_alphanumeric()
    {
        var value = Str.Random(32);
        Assert.Equal(32, value.Length);
        Assert.All(value, c => Assert.True(char.IsAsciiLetterOrDigit(c)));
    }

    [Fact]
    public void Of_is_fluent() =>
        Assert.Equal("judul-baru", Str.Of("  Judul Baru ").Trim().Lower().Replace(" ", "-").ToString());
}

public class ArrTest
{
    static Dictionary<string, object?> Data() => new()
    {
        ["user"] = new Dictionary<string, object?>
        {
            ["name"] = "Ali",
            ["address"] = new Dictionary<string, object?> { ["city"] = "Bandung" },
        },
        ["active"] = true,
    };

    [Fact]
    public void Get_uses_dot_notation_and_fallback()
    {
        Assert.Equal("Bandung", Arr.Get(Data(), "user.address.city", "-"));
        Assert.Equal("-", Arr.Get(Data(), "user.address.zip", "-"));
        Assert.Equal("-", Arr.Get(Data(), "active.nested", "-"));
    }

    [Fact]
    public void Set_creates_nested_dictionaries()
    {
        var data = new Dictionary<string, object?>();
        Arr.Set(data, "user.address.city", "Jakarta");
        Assert.Equal("Jakarta", Arr.Get<string>(data, "user.address.city"));
    }

    [Fact]
    public void Dot_and_Undot_roundtrip()
    {
        var flat = Arr.Dot(Data());
        Assert.Equal("Bandung", flat["user.address.city"]);
        Assert.Equal(true, flat["active"]);
        Assert.Equal("Bandung", Arr.Get<string>(Arr.Undot(flat), "user.address.city"));
    }

    [Fact]
    public void Only_and_Wrap()
    {
        Assert.Equal(["active"], Arr.Only(Data(), "active", "missing").Keys);
        Assert.Empty(Arr.Wrap(null));
        Assert.Equal(["abc"], Arr.Wrap("abc"));
        Assert.Equal([1, 2], Arr.Wrap(new[] { 1, 2 }).Cast<int>());
        Assert.Equal([5], Arr.Wrap(5).Cast<int>());
    }
}

public class CollectionTest
{
    record Order(int CustomerId, decimal Amount, bool Paid);

    [Fact]
    public void Pipeline_from_plan()
    {
        Order[] orders = [new(1, 10, true), new(2, 50, true), new(1, 30, true), new(3, 99, false)];

        var totals = Collect(orders)
            .Where(o => o.Paid)
            .GroupBy(o => o.CustomerId)
            .Map((g, key) => new { Customer = (int)key, Total = g.Sum(o => o.Amount) })
            .SortByDesc(x => x.Total)
            .Take(10);

        Assert.Equal([2, 1], totals.Pluck(x => x.Customer));
        Assert.Equal(40, totals.KeyBy(x => x.Customer)[1].Total);
        Assert.Equal([1, 1], totals.Chunk(1).Map(c => c.Count));
    }
}
