# Database: Query Builder

- [Introduction](#introduction)
- [Running Database Queries](#running-database-queries)
    - [Retrieving All Rows From a Table](#retrieving-all-rows-from-a-table)
    - [Retrieving a Single Row](#retrieving-a-single-row)
    - [Aggregates](#aggregates)
- [Where Clauses](#where-clauses)
- [Ordering and Limit](#ordering-and-limit)
- [Insert Statements](#insert-statements)
- [Update Statements](#update-statements)
- [Delete Statements](#delete-statements)
- [Model Queries](#model-queries)
- [Not Yet Available](#not-yet-available)

<a name="introduction"></a>

## Introduction

`DB.Table` is a small query builder that works on table and column names, like Laravel's `DB::table()`. It is meant for quick queries where a model is not worth it: pivot tables, framework tables such as `jobs`, admin scripts. For everyday work, [models](models.md) and their LINQ-based `Query<T>` are richer and type-checked.

Every value is sent as a query parameter, and table and column names are quoted for the active database, so the same code runs on SQLite, PostgreSQL, MySQL, and SQL Server.

<a name="running-database-queries"></a>

## Running Database Queries

<a name="retrieving-all-rows-from-a-table"></a>

### Retrieving All Rows From a Table

`DB.Table` starts a query on the default connection; `Get` returns every matching row as a case-insensitive `Dictionary<string, object?>`:

```csharp
var users = await DB.Table("users").Get();

foreach (var user in users)
{
    Console.WriteLine(user["name"]);
}
```

For another connection, start from `DB.Connection("pgsql").Table("users")`.

<a name="retrieving-a-single-row"></a>

### Retrieving a Single Row

`First` returns the first matching row, or `null` when nothing matches:

```csharp
var author = await DB.Table("authors").Where("is_active", true).First();

var name = author?["name"];
```

<a name="aggregates"></a>

### Aggregates

`Count` returns the number of matching rows as a `long`, and `Exists` tells you whether there is at least one:

```csharp
var tagged = await DB.Table("book_tag").Where("book_id", book.Id).Count();

if (await DB.Table("authors").Where("name", "Other").Exists())
{
    // ...
}
```

<a name="where-clauses"></a>

## Where Clauses

`Where(column, value)` compares with `=`. `Where(column, operator, value)` takes one of these operators: `=`, `!=`, `<>`, `<`, `>`, `<=`, `>=`, `like`, `not like`. Any other operator throws an `ArgumentException`, so user input can never inject SQL through the operator:

```csharp
var cheap = await DB.Table("books")
    .Where("price", "<", 20)
    .Where("title", "like", "DotBlaze%")
    .Get();
```

Several `Where` calls are joined with `AND`. A `null` value becomes `IS NULL` (with `=`) or `IS NOT NULL` (with `!=` or `<>`):

```csharp
var live = await DB.Table("books").Where("deleted_at", null).Get();
var trashed = await DB.Table("books").Where("deleted_at", "!=", null).Get();
```

<a name="ordering-and-limit"></a>

## Ordering and Limit

`OrderBy(column, descending: false)` adds an `ORDER BY`; call it more than once to sort by several columns. `Limit(count)` caps the number of rows:

```csharp
var latest = await DB.Table("posts")
    .OrderBy("created_at", descending: true)
    .Limit(10)
    .Get();
```

> [!WARNING]
> `Limit` is applied while reading the results, not as SQL `LIMIT`/`TOP`. The database still runs the full query; DotBlaze stops reading after `count` rows. That is fine for small tables. For large ones, use a model query with `Take`, which becomes real SQL.

<a name="insert-statements"></a>

## Insert Statements

`Insert` takes an anonymous object (or a dictionary) whose property names are the column names, and returns the number of inserted rows:

```csharp
await DB.Table("authors").Insert(new { name = "Raw", password = "x", settings = "{}", is_active = true });
```

Property names are used exactly as written, so use the column names (`is_active`, not `IsActive`).

<a name="update-statements"></a>

## Update Statements

`Update` sets the given columns on every matching row and returns the number of affected rows:

```csharp
var affected = await DB.Table("authors")
    .Where("name", "like", "Ra%")
    .Update(new { name = "Renamed" });
```

<a name="delete-statements"></a>

## Delete Statements

`Delete` removes every matching row:

```csharp
await DB.Table("sessions").Where("last_activity", "<", cutoff).Delete();
```

> [!WARNING]
> `Update` and `Delete` without a `Where` affect the whole table.

`DB.Table` queries go straight to the database. They do not fire [model events](models.md#events), set timestamps, or respect soft deletes.

<a name="model-queries"></a>

## Model Queries

Most queries in a DotBlaze app go through models instead. `Model<T>.Query()` (or any static starter such as `Where`) returns a `Query<T>` that wraps EF Core's `IQueryable<T>`, so conditions are ordinary C# lambdas:

```csharp
var books = await Book.Where(b => b.Price < 20)
    .OrderByDesc(b => b.Price)
    .Take(10)
    .Get();
```

See [Retrieving Models](models.md#retrieving-models) for the full list of methods, and `AsQueryable()` for anything EF Core supports that `Query<T>` does not wrap.

<a name="not-yet-available"></a>

## Not Yet Available

`DB.Table` is intentionally small. It has no `select` of specific columns, joins, `orWhere`, `whereIn`, grouping, `insertGetId`, upserts, or chunking. Use `DB.Select` with raw SQL or a model query for those.
