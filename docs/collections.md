# Collections

- [Introduction](#introduction)
    - [Creating Collections](#creating-collections)
    - [Collections and LINQ](#collections-and-linq)
- [Available Methods](#available-methods)
- [Model Collections](#model-collections)

<a name="introduction"></a>

## Introduction

`DotBlaze.Support.Collection<T>` is a fluent wrapper over LINQ, in the style of Laravel's `Illuminate\Support\Collection`. It lets you chain operations with Laravel's method names:

```csharp
var totals = Collect(orders)
    .Where(o => o.Paid)
    .GroupBy(o => o.CustomerId)
    .Map(g => new { Customer = g.Key, Total = g.Sum(o => o.Amount) })
    .SortByDesc(x => x.Total)
    .Take(10);
```

Like Laravel's collections, a `Collection<T>` is not changed by its methods: each method returns a new collection. The items are copied into a list when the collection is created, so a collection is always evaluated, never lazy.

<a name="creating-collections"></a>

### Creating Collections

Use the `Collect` function (imported globally by the template through `using static DotBlaze.Support.Functions`), or the constructor:

```csharp
var numbers = Collect(new[] { 1, 2, 3 });

var users = new Collection<User>(list);
```

<a name="collections-and-linq"></a>

### Collections and LINQ

`Collection<T>` implements `IEnumerable<T>`, so you can `foreach` over it, pass it to any method that accepts a sequence, and use every LINQ operator. The methods listed below return a `Collection<T>`, so they can be chained. Other LINQ operators (such as `Sum`, `Any`, `Select`, or `Skip`) also work, but return the usual LINQ types; wrap the result in `Collect(...)` to continue with collection methods:

```csharp
var total = Collect(orders).Where(o => o.Paid).Sum(o => o.Amount);

var page = Collect(Collect(orders).Skip(20)).Take(10);
```

<a name="available-methods"></a>

## Available Methods

| Method | Description |
|---|---|
| `Count` | The number of items (a property). |
| `Where(predicate)` | Items that pass the test. Laravel's `filter()`. |
| `Map(selector)` | Transform every item. |
| `Pluck(selector)` | Same as `Map`; reads like Laravel's `pluck()`. Takes a lambda, not a string key: `Pluck(u => u.Email)`. |
| `GroupBy(key)` | Group the items; each item of the result is an `IGrouping<TKey, T>` with a `Key`. |
| `SortBy(key)` | Sort ascending by a key. |
| `SortByDesc(key)` | Sort descending by a key. |
| `Take(count)` | The first `count` items. |
| `Chunk(size)` | Split into collections of at most `size` items. |
| `KeyBy(key)` | A `Dictionary<TKey, T>` keyed by the given key. As in Laravel, a duplicate key keeps the last item. |
| `First()` | The first item, or `default` when the collection is empty (it does not throw, unlike LINQ's `First()`). |
| `IsEmpty()` | `true` when there are no items. |

Some examples:

```csharp
var customers = totals.Pluck(x => x.Customer);           // Collection<int>
var byCustomer = totals.KeyBy(x => x.Customer);          // Dictionary<int, ...>
byCustomer[1].Total;

foreach (var chunk in Collect(users).Chunk(100))
{
    // chunk is a Collection<User> with up to 100 users
}
```

> [!NOTE]
> DotBlaze's collection covers the methods above. For anything else Laravel offers (`sum`, `avg`, `unique`, `contains`, `flatMap`, ...), use the equivalent LINQ operator.

<a name="model-collections"></a>

## Model Collections

Queries that return several models give you a `Collection<T>`, so results feel like Eloquent's:

```csharp
Collection<Post> posts = await Post.Where(p => p.Published).Get();
Collection<User> users = await User.All();
Collection<string> emails = await User.Query().Pluck(u => u.Email);
```

A paginated query exposes its page of results as a collection in `Paginator<T>.Items`. See [Models](models.md) and [Pagination](pagination.md).
