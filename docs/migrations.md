# Database: Migrations

- [Introduction](#introduction)
- [Complete Example: Schema and Model Together](#complete-example)
- [Generating Migrations](#generating-migrations)
- [Migration Structure](#migration-structure)
    - [Setting the Migration Connection](#setting-the-migration-connection)
- [Running Migrations](#running-migrations)
    - [Rolling Back Migrations](#rolling-back-migrations)
    - [Drop All Tables and Migrate](#drop-all-tables-and-migrate)
    - [Migration Status](#migration-status)
- [Tables](#tables)
    - [Creating Tables](#creating-tables)
    - [Updating Tables](#updating-tables)
    - [Renaming and Dropping Tables](#renaming-and-dropping-tables)
    - [Checking for Tables and Columns](#checking-for-tables-and-columns)
- [Columns](#columns)
    - [Available Column Types](#available-column-types)
    - [Column Modifiers](#column-modifiers)
    - [Changing Columns](#changing-columns)
    - [Renaming Columns](#renaming-columns)
    - [Dropping Columns](#dropping-columns)
- [Indexes](#indexes)
    - [Creating Indexes](#creating-indexes)
    - [Dropping Indexes](#dropping-indexes)
    - [Foreign Key Constraints](#foreign-key-constraints)
- [Database Differences](#database-differences)

<a name="introduction"></a>

## Introduction

Migrations are version control for your database schema. Like Laravel, DotBlaze migrations are hand-written classes with an `Up` and a `Down` method that use the `Schema` builder. One migration works on every supported database: DotBlaze turns the `Schema` calls into EF Core migration operations, and the active database provider generates the SQL.

DotBlaze does not use EF Core Migrations or `EnsureCreated`. EF Core only maps models to the tables your migrations create; `db:check` tells you when the two drift apart (see [Checking the Schema](database.md#checking-the-schema)).

<a name="generating-migrations"></a>

## Generating Migrations

Migrations live in `database/migrations`. Create one with the [generator](console.md#generating-code):

```shell
dotblaze make:migration create_posts_table
dotblaze make:migration add_votes_to_posts_table
```

A `create_x_table` name produces a `Schema.Create` stub, a name ending in `_to_x_table`, `_from_x_table`, or `_in_x_table` produces a `Schema.Table` stub, and `--create=table` / `--table=table` pick the table explicitly. You can also write the class by hand: any non-abstract class that extends `DotBlaze.Migration` in the application assembly is discovered automatically.

Every migration needs a `[Migration]` attribute with a name in Laravel's `yyyy_MM_dd_HHmmss_description` format. The name decides the order in which migrations run (ordinal string sort) and is what gets recorded in the `migrations` table:

```csharp
namespace App.Database.Migrations;

[Migration("2026_11_26_000000_create_posts_table")]
public class CreatePostsTable : Migration
{
    // ...
}
```

A migration without the attribute makes every `migrate` command fail with an error naming the class.

<a name="migration-structure"></a>

## Migration Structure

`Up` adds tables, columns, or indexes; `Down` reverses what `Up` did:

```csharp
[Migration("2026_11_26_000000_create_posts_table")]
public class CreatePostsTable : Migration
{
    public override void Up() => Schema.Create("posts", t =>
    {
        t.Id();
        t.ForeignId("user_id").Constrained().CascadeOnDelete();
        t.String("title");
        t.Text("body");
        t.Timestamps();
    });

    public override void Down() => Schema.DropIfExists("posts");
}
```

`Up` and `Down` are synchronous: they only describe the changes, which DotBlaze then executes. `Schema` can only be used inside them; calling it anywhere else throws.

<a name="setting-the-migration-connection"></a>

### Setting the Migration Connection

A migration runs on the default connection. Override `Connection` to run it on another connection from `config/Database.cs`:

```csharp
public override string? Connection => "pgsql";
```

The record of which migrations have run is always kept in the `migrations` table on the **default** connection.

<a name="running-migrations"></a>

## Running Migrations

Built-in commands run through the application itself, like `php artisan`:

```shell
dotblaze migrate
```

Every migration that has not run yet is executed in name order and recorded in the `migrations` table with a new batch number. The table is created on first use. Add `--seed` to run the `DatabaseSeeder` afterwards (see [Seeding](seeding.md)).

<a name="rolling-back-migrations"></a>

### Rolling Back Migrations

`migrate:rollback` runs `Down` for every migration in the last batch, newest first:

```shell
dotblaze migrate:rollback
```

`migrate:reset` rolls back every migration:

```shell
dotblaze migrate:reset
```

If the `migrations` table lists a migration whose class no longer exists, the rollback stops with an error.

<a name="drop-all-tables-and-migrate"></a>

### Drop All Tables and Migrate

`migrate:fresh` drops **every table** on the default connection (not only those created by migrations) and then runs all migrations:

```shell
dotblaze migrate:fresh
dotblaze migrate:fresh --seed
```

> [!WARNING]
> `migrate:fresh` does not call `Down` and asks no questions. Never point it at a database you care about. Tables on other connections are not dropped.

<a name="migration-status"></a>

### Migration Status

`migrate:status` lists every migration with its batch number, or `Pending`:

```shell
dotblaze migrate:status
```

```text
  Ran [1]    0001_01_01_000000_create_users_table
  Ran [1]    0001_01_01_000001_create_jobs_table
  Pending    2026_11_26_000000_create_posts_table
```

<a name="tables"></a>

## Tables

<a name="creating-tables"></a>

### Creating Tables

`Schema.Create` takes the table name and a closure that receives a `Blueprint`:

```csharp
Schema.Create("users", t =>
{
    t.Id();
    t.String("name");
    t.String("email").Unique();
    t.String("password");
    t.Timestamps();
});
```

Table and column names are used exactly as written. Use the plural snake_case names that models expect (`users`, `created_at`), see [Model Conventions](models.md#model-conventions).

<a name="updating-tables"></a>

### Updating Tables

`Schema.Table` changes an existing table. Columns and indexes defined in the closure are added:

```csharp
Schema.Table("users", t =>
{
    t.String("phone").Nullable();
    t.Index("phone");
});
```

The closure can also [change](#changing-columns), [rename](#renaming-columns), and [drop](#dropping-columns) columns. Whatever order you write them in, one `Schema.Table` call first drops foreign keys, indexes, and columns, then renames columns, and then adds and changes columns, foreign keys, and indexes.

<a name="renaming-and-dropping-tables"></a>

### Renaming and Dropping Tables

```csharp
Schema.Rename("posts", "articles");

Schema.Drop("users");
Schema.DropIfExists("users");
```

<a name="checking-for-tables-and-columns"></a>

### Checking for Tables and Columns

```csharp
if (!Schema.HasTable("tags")) Schema.Create("tags", t => { /* ... */ });
if (Schema.HasColumn("users", "phone", "nickname")) { /* the table has all of these columns */ }
```

Both look at the database. Changes described earlier in the same migration have not run yet, so they are not seen.

<a name="columns"></a>

## Columns

<a name="available-column-types"></a>

### Available Column Types

| Method | Column | Model property |
|---|---|---|
| `t.Id()` | Auto-increment `bigint` primary key named `id` (pass a name to change it) | `long Id` |
| `t.Increments("id")` | Auto-increment `int` primary key | `int Id` |
| `t.String("name", length = 255)` | Variable-length string | `string` |
| `t.Text("body")` | Unlimited text | `string` |
| `t.Json("data")` | Text column for JSON (use a [`JsonCast`](models-mutators.md#json-casting) on the model) | your type |
| `t.Integer("votes")` | `int` | `int` |
| `t.BigInteger("views")` | `bigint` | `long` |
| `t.SmallInteger("rank")` | `smallint` | `short` |
| `t.Boolean("is_active")` | Boolean | `bool` |
| `t.Decimal("price", precision = 8, scale = 2)` | Decimal | `decimal` |
| `t.Double("ratio")` | Double | `double` |
| `t.Date("born_on")` | Date | `DateOnly` |
| `t.DateTime("published_at")` | Date and time | `DateTime` |
| `t.Timestamp("seen_at")` | Same as `DateTime` | `DateTime` |
| `t.Uuid("uuid")` | GUID | `Guid` |
| `t.Binary("data")` | Binary | `byte[]` |
| `t.Vector("embedding", dimensions)` | pgvector `vector(dimensions)` on PostgreSQL; JSON text elsewhere. `.Index()` adds an HNSW cosine index on PostgreSQL. See [Vector Search](ai-sdk.md#vector-search) | `float[]` |
| `t.ForeignId("user_id")` | `bigint` for a foreign key | `long UserId` |
| `t.Timestamps()` | Nullable `created_at` and `updated_at` | `DateTime? CreatedAt`, `UpdatedAt` |
| `t.SoftDeletes()` | Nullable `deleted_at` | `DateTime? DeletedAt` |
| `t.RememberToken()` | Nullable `remember_token`, length 100 | `string?` |

The exact SQL type is chosen by the database provider (for example `TEXT` for strings on SQLite, `character varying(255)` on PostgreSQL).

When a table has an `Id()` or `Increments()` column and no explicit `Primary(...)`, that column becomes the primary key.

<a name="column-modifiers"></a>

### Column Modifiers

Modifiers chain onto a column definition:

```csharp
t.String("nickname").Nullable();
t.Boolean("is_active").Default(true);
t.DateTime("joined_at").DefaultSql("CURRENT_TIMESTAMP");
t.String("email").Unique();
t.String("title").Index();
```

| Modifier | Description |
|---|---|
| `.Nullable(bool value = true)` | Allow `NULL`. Columns are `NOT NULL` by default. |
| `.Default(value)` | Default value. |
| `.DefaultSql("...")` | Default as a raw SQL expression. |
| `.Unique()` | Add a unique index on the column. |
| `.Index()` | Add an index on the column. |
| `.Length(n)` | Maximum length. |
| `.Precision(p, s)` | Precision and scale. |

<a name="changing-columns"></a>

### Changing Columns

End a definition with `Change()` to apply it to an existing column:

```csharp
Schema.Table("posts", t =>
{
    t.String("title", 500).Change();
    t.Integer("votes").Nullable().Default(0).Change();
});
```

The definition is complete, as in Laravel: a default or `Nullable()` that you do not repeat is removed. Indexes and foreign keys stay. Existing values are converted, and the migration fails if a value does not fit.

| Database | Notes |
|---|---|
| PostgreSQL | Values are cast to the new type, for example text to a number. |
| MySQL | Runs `MODIFY COLUMN`. |
| SQL Server | Drop the indexes on the column first, and create them again after the change. |
| Oracle | A column that has values can only get longer or change from a string to `Text`; its indexes are then dropped. |
| SQLite | The table is [rebuilt](#database-differences). Lengths are not enforced. |

<a name="renaming-columns"></a>

### Renaming Columns

```csharp
Schema.Table("posts", t => t.RenameColumn("body", "content"));
```

Indexes and foreign keys on the column keep working and keep their names.

<a name="dropping-columns"></a>

### Dropping Columns

```csharp
Schema.Table("users", t => t.DropColumn("phone", "nickname"));
```

`DropConstrainedForeignId("user_id")` drops a column together with its [foreign key](#foreign-key-constraints).

SQLite uses [native DROP COLUMN](https://sqlite.org/lang_altertable.html#alter_table_drop_column). Remove dependent indexes, triggers and other schema references before dropping a column.

<a name="indexes"></a>

## Indexes

<a name="creating-indexes"></a>

### Creating Indexes

Besides the `.Unique()` and `.Index()` modifiers, a blueprint can create composite indexes and a composite primary key:

```csharp
Schema.Create("book_tag", t =>
{
    t.ForeignId("book_id").Constrained().CascadeOnDelete();
    t.ForeignId("tag_id").Constrained().CascadeOnDelete();
    t.Primary("book_id", "tag_id");
});

t.Index("author_id", "published_at");
t.Unique("account_id", "email");
```

Indexes are named `{table}_{columns}_index` or `{table}_{columns}_unique`, like Laravel.

For a provider-specific index on the default connection, check `DB.Connection().Dialect` and call `Schema.Sql` with a fixed DDL statement inside `Up` or `Down`. The migrator records the statement in order alongside the schema operations. Use only trusted SQL literals. The [Scout database driver](../src/DotBlaze.Scout/DatabaseIndex.cs) shows how to select the appropriate full-text index and remove it on rollback.

<a name="dropping-indexes"></a>

### Dropping Indexes

Name the columns of the index. Use `DropIndexNamed` for an index with another name, for example one created before its column was renamed:

```csharp
Schema.Table("posts", t =>
{
    t.DropIndex("author_id", "published_at");
    t.DropUnique("slug");
    t.DropIndexNamed("posts_search");
});
```

MySQL keeps an index that a foreign key needs: drop the foreign key first.

<a name="foreign-key-constraints"></a>

### Foreign Key Constraints

`ForeignId` creates the `bigint` column; `Constrained` adds the foreign key. Without arguments, the referenced table is guessed from the column name (`user_id` → `users.id`); pass a table and column to override it:

```csharp
t.ForeignId("user_id").Constrained();
t.ForeignId("author_id").Constrained("users");
t.ForeignId("parent_code").Constrained("categories", "code");
```

Choose what happens when the parent row is deleted:

```csharp
t.ForeignId("user_id").Constrained().CascadeOnDelete();
t.ForeignId("editor_id").Nullable().Constrained("users").NullOnDelete();
```

Without either, the database refuses to delete a parent that still has children. `CascadeOnDelete` and `NullOnDelete` must come after `Constrained`. Foreign keys are named `{table}_{column}_foreign`.

Add a foreign key to an existing column with `Change()`, and drop one with `DropForeign`, or `DropForeignNamed` if it has another name:

```csharp
Schema.Table("posts", t => t.ForeignId("user_id").Constrained().Change());
Schema.Table("posts", t => t.DropForeign("user_id"));
```

<a name="database-differences"></a>

## Database Differences

The same migration runs everywhere, but each database still has its own limits. In particular, SQLite cannot change a column, or add or drop a foreign key, on an existing table. DotBlaze then creates a new table, copies the rows, and gives it the old name. The whole migration runs in one transaction, and fails if rows would be left without their parent. Indexes, triggers, `CHECK` constraints, and generated columns are kept. This takes time on a large table, and cannot run inside a transaction you opened yourself.

On MySQL and Oracle, a failed migration can be partly applied: these databases commit after every schema change.

`Schema.DropIfExists` runs `DROP TABLE IF EXISTS`, which every supported database understands.

`Schema.EnsureVectorExtensionExists()` runs `CREATE EXTENSION IF NOT EXISTS vector` on PostgreSQL (call it before creating `Vector` columns) and does nothing on other databases, where vectors are stored as JSON text.

<a name="complete-example"></a>

## Complete Example: Schema and Model Together

Use the [full `CreatePostsTable` and `Post` files](examples.md#model-and-migration). They agree on `long` IDs, required title/body, nullable UTC timestamps, and the author foreign key.

```shell
# Run from the Blog application after adding those files.
dotnet build
dotblaze migrate
dotblaze migrate:status
dotblaze db:check
```

Expected: the post migration is marked as run and `db:check` reports no missing model columns. Running `migrate` again does not recreate the table. To practice rollback, use a disposable learning database: `migrate:rollback` runs `Down` for the entire last batch, so it may drop more than the posts table if other migrations ran in that batch.

The [foreign-key test](database-testing.md#complete-example) proves cascading deletion, and the [transaction test](database.md#complete-example) proves application writes roll back. Keep migration IDs stable after deployment; adding a new model field requires a new migration rather than editing an already-applied `Up`.
