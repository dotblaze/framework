# Models: Relationships

- [Introduction](#introduction)
- [Defining Relationships](#defining-relationships)
    - [One to Many](#one-to-many)
    - [One to Many (Inverse) / Belongs To](#one-to-many-inverse)
    - [One to One](#one-to-one)
    - [Many to Many](#many-to-many)
    - [Non-Conventional Names](#non-conventional-names)
- [Querying Relations](#querying-relations)
    - [Querying Relationship Existence](#querying-relationship-existence)
- [Eager Loading](#eager-loading)
    - [Nested Eager Loading](#nested-eager-loading)
    - [Lazy Eager Loading](#lazy-eager-loading)
    - [No Lazy Loading](#no-lazy-loading)
- [Inserting Related Models](#inserting-related-models)
    - [Many to Many Relationships](#updating-many-to-many-relationships)

<a name="introduction"></a>

## Introduction

In Eloquent, relationships are methods (`hasMany`, `belongsTo`). In DotBlaze they are plain properties, EF Core navigation properties: a collection for "many" and a single model for "one". EF Core works out the relationship from the property types and the foreign key property, and DotBlaze applies Laravel's naming conventions to the tables and columns.

| Eloquent | DotBlaze |
|---|---|
| `hasMany(Post::class)` | `public List<Post> Posts { get; set; } = [];` |
| `belongsTo(User::class)` | `public long UserId { get; set; }` and `public User? User { get; set; }` |
| `hasOne(Profile::class)` | `public Profile? Profile { get; set; }` |
| `belongsToMany(Tag::class)` | `public List<Tag> Tags { get; set; } = [];` on both sides |

<a name="defining-relationships"></a>

## Defining Relationships

<a name="one-to-many"></a>

### One to Many

A user has many posts. The parent gets a collection property:

```csharp
public class User : Model<User>
{
    public long Id { get; set; }
    // ...
    public List<Post> Posts { get; set; } = [];
}
```

<a name="one-to-many-inverse"></a>

### One to Many (Inverse) / Belongs To

The child has the foreign key property and, optionally, a property for the parent. `UserId` maps to the `user_id` column:

```csharp
public class Post : Model<Post>
{
    public long Id { get; set; }
    public long UserId { get; set; }
    // ...
    public User? User { get; set; }
}
```

The matching migration column:

```csharp
t.ForeignId("user_id").Constrained().CascadeOnDelete();
```

Make the foreign key `long?` when the relationship is optional.

<a name="one-to-one"></a>

### One to One

A one-to-one relationship is a single navigation property on both sides, with the foreign key on the dependent side:

```csharp
public class User : Model<User>
{
    public long Id { get; set; }
    public Profile? Profile { get; set; }
}

public class Profile : Model<Profile>
{
    public long Id { get; set; }
    public long UserId { get; set; }
    public User? User { get; set; }
}
```

Give the foreign key column a unique index in the migration (`t.ForeignId("user_id").Unique().Constrained()`).

<a name="many-to-many"></a>

### Many to Many

Give both models a collection of the other:

```csharp
public class Book : Model<Book>
{
    public long Id { get; set; }
    // ...
    public List<Tag> Tags { get; set; } = [];
}

public class Tag : Model<Tag>
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public List<Book> Books { get; set; } = [];
}
```

The pivot table follows Laravel's convention: the two singular table names in alphabetical order, joined by `_`, with a `{singular}_id` column for each side. For `books` and `tags` that is `book_tag` with `book_id` and `tag_id`. You create it in a migration like any other table:

```csharp
Schema.Create("book_tag", t =>
{
    t.ForeignId("book_id").Constrained().CascadeOnDelete();
    t.ForeignId("tag_id").Constrained().CascadeOnDelete();
    t.Primary("book_id", "tag_id");
});
```

The pivot table has no model, so it cannot carry extra columns (such as timestamps) yet.

<a name="non-conventional-names"></a>

### Non-Conventional Names

When the foreign key does not follow the `{Navigation}Id` naming, or a model has two relationships to the same model, use EF Core's standard data annotations from `System.ComponentModel.DataAnnotations.Schema`:

```csharp
public class Post : Model<Post>
{
    public long Id { get; set; }

    public long WriterId { get; set; }
    [ForeignKey(nameof(WriterId))] public User? Writer { get; set; }
}
```

`[InverseProperty]` pairs up navigation properties when EF Core cannot tell which belong together.

<a name="querying-relations"></a>

## Querying Relations

Relationships are ordinary properties, so to query "the posts of this user", query the related model by its foreign key:

```csharp
var posts = await Post.Where(p => p.UserId == user.Id).OrderByDesc(p => p.Id).Get();
```

<a name="querying-relationship-existence"></a>

### Querying Relationship Existence

Navigation properties can be used inside `Where` lambdas; EF Core turns them into SQL joins or subqueries. This replaces Eloquent's `has` and `whereHas`:

```csharp
// Authors with at least one book
var authors = await Author.Where(a => a.Books.Any()).Get();

// Authors with a book over 20
var authors = await Author.Where(a => a.Books.Any(b => b.Price > 20)).Get();

// Books by active authors
var books = await Book.Where(b => b.Author!.IsActive).Get();
```

<a name="eager-loading"></a>

## Eager Loading

Navigation properties are empty until you load them. `With` loads relationships together with the query, so a list of posts with their authors takes one query instead of one per post:

```csharp
var posts = await Post.With(p => p.User).OrderByDesc(p => p.Id).Paginate(10);

foreach (var post in posts.Items)
{
    Console.WriteLine(post.User?.Name);
}
```

Call `With` several times to load several relationships:

```csharp
var book = await Book.With(b => b.Author).With(b => b.Tags).Where(b => b.Id == id).First();
```

<a name="nested-eager-loading"></a>

### Nested Eager Loading

Pass a dotted path of property names to load relationships of relationships:

```csharp
var authors = await Author.With("Books.Tags").Get();
```

<a name="lazy-eager-loading"></a>

### Lazy Eager Loading

`Load` loads a relationship on a model you already have, like Eloquent's `$model->load()`. It works for single models and collections, and returns the model:

```csharp
public async Task<IActionResult> Show(Post post)
{
    await post.Load(p => p.User);
    return View(post);
}

await author.Load(a => a.Books);
```

`Load` takes one relationship per call; use `With` with a dotted path for nested ones.

<a name="no-lazy-loading"></a>

### No Lazy Loading

DotBlaze does not lazy load, by design: reading `post.User` never runs a query. An unloaded reference is `null` and an unloaded collection is empty. This keeps queries visible and avoids accidental N+1 problems.

> [!NOTE]
> EF Core fills navigation properties with models already tracked in the same scope. If you loaded user 1 earlier in the request, `post.User` may already be set even without `With`. Do not rely on this; load what you use.

<a name="inserting-related-models"></a>

## Inserting Related Models

Set the foreign key and save the child:

```csharp
var book = new Book { AuthorId = author.Id, Title = "DotBlaze in Action" };
await book.Save();
```

Keep foreign keys out of `[Fillable]` and set them directly, then mass-assign the rest:

```csharp
var post = new Post { UserId = (long)Auth.Id()! };
await post.Update(new { request.Title, request.Body });
```

<a name="updating-many-to-many-relationships"></a>

### Many to Many Relationships

When you save a **new** model, related models added to its collections are saved with it, including the pivot rows:

```csharp
var book = new Book { AuthorId = author.Id, Title = "T" };
book.Tags.Add(new Tag { Name = "one" });
book.Tags.Add(new Tag { Name = "two" });
await book.Save();   // inserts the book, two tags, and two book_tag rows
```

> [!NOTE]
> To attach or detach on an existing model, add to or remove from its collection and call `Save`. When the relationship collections are the only changes, `Save` writes the pivot rows without firing model events or touching timestamps, like Laravel's `attach` and `detach`.

There are no `attach`, `detach`, or `sync` helpers; change the collection and save instead.
