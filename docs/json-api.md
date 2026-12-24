# JSON:API Resources

- [Introduction](#introduction)
- [Complete Example: Posts With an Author](#complete-example)
- [Defining Resources](#defining-resources)
    - [Attributes](#attributes)
    - [Relationships](#relationships)
    - [Type, ID, Links and Meta](#type-id-links-and-meta)
- [Returning Resources](#returning-resources)
- [Query String](#query-string)
- [Differences From Laravel](#differences-from-laravel)

<a name="introduction"></a>

## Introduction

[JSON:API](https://jsonapi.org) is a standard format for JSON responses: every object has a `type` and an `id`, related objects are sent once in `included`, and clients choose relationships and fields in the query string. A `JsonApiResource<T>` turns a model into that format, like Laravel's `JsonApiResource`.

For your own format, use [`ApiResource<T>`](operations.md#api-and-data-packages) instead.

<a name="complete-example"></a>

## Complete Example: Posts With an Author

The [sample application](../samples/SampleApp/app/Http/Resources/PostResource.cs) contains this resource, and [its tests](../tests/SampleApp.Tests/JsonApiTest.cs) check the responses. Create a resource with `dotblaze make:resource PostResource --json-api`:

```csharp
public class PostResource : JsonApiResource<Post>
{
    protected override object Attributes(Post post) => new { post.Title, post.Body };

    protected override void Relationships(JsonApiRelationships<Post> relationships) => relationships
        .One(p => p.User, new AuthorResource(), name: "author")
        .Many(p => p.Tags, new TagResource());
}
```

Return it from an action:

```csharp
public async Task<IActionResult> Index() => new PostResource().Page(await Post.Query().Paginate(10));

public IActionResult Show(Post post) => new PostResource().One(post);
```

`GET /api/json/posts/1?include=author&fields[posts]=title` then answers:

```json
{
    "data": {
        "type": "posts",
        "id": "1",
        "attributes": { "title": "Hello" },
        "relationships": { "author": { "data": { "type": "authors", "id": "7" } } }
    },
    "included": [
        { "type": "authors", "id": "7", "attributes": { "name": "Budi" } }
    ]
}
```

<a name="defining-resources"></a>

## Defining Resources

<a name="attributes"></a>

### Attributes

`Attributes` returns an anonymous object or a dictionary. Only what it names is sent. Names become camelCase, except dictionary keys, which stay as they are.

Wrap a value that is expensive to compute in `Lazy`; it is skipped when the client asks for other fields:

```csharp
protected override object Attributes(Post post) => new
{
    post.Title,
    WordCount = Lazy(() => post.Body.Split(' ').Length),
};
```

<a name="relationships"></a>

### Relationships

`Relationships` lists what clients may ask for with `?include=`. Nothing is loaded or sent until they do. A relationship is loaded with one query for all models of the response, unless it was loaded already (`With` or `Load`).

`when` hides related models the client may not see:

```csharp
relationships.Many(p => p.Comments, new CommentResource(), when: c => c.IsPublic);
```

> [!WARNING]
> Clients can combine relationships: `?include=author.posts` returns all posts of an author if `AuthorResource` allows `posts`. Use `when`, or a global scope on the model, for models that are not visible to everyone.

An include goes at most three relationships deep. Override `MaxIncludeDepth` on the resource that the action returns to change that.

<a name="type-id-links-and-meta"></a>

### Type, ID, Links and Meta

The type is the plural of the class name in snake case: `BlogPostResource` gives `blog_posts`. Override `Type` and `Id` to change them, and `Links` and `Meta` to add those to each object:

```csharp
public override string Type => "articles";

protected override object Links(Post post) => new { self = URL.Route("posts.show", new { post = post.Id }) };
protected override object Meta(Post post) => new { readableTime = post.CreatedAt?.ToString("d MMMM") };
```

<a name="returning-resources"></a>

## Returning Resources

| Method | `data` |
|---|---|
| `One(model)` | One object, or `null` for no model |
| `Many(models)` | A list |
| `Page(paginator)` | A list, with page links in `links` and the page numbers in `meta`; for `Paginate`, `SimplePaginate`, and `CursorPaginate` |

Each returns a result you can add to:

```csharp
return new PostResource().One(post)
    .Include("author")              // whether or not the client asks for it
    .WithMeta(new { version = 2 })
    .Status(201);
```

`WithLinks` and `WithMeta` replace the links and meta of `Page`. `IgnoreQuery()` ignores `include` and `fields` in the query string. The response's content type is `application/vnd.api+json`.

<a name="query-string"></a>

## Query String

| Parameter | |
|---|---|
| `include=author,comments.author` | Relationships to include. One the resource does not list, or that goes too deep, gives a `400` response with a JSON:API `errors` object. |
| `fields[posts]=title,body` | Only these attributes for objects of type `posts`. |

Filtering and sorting are up to the action.

<a name="differences-from-laravel"></a>

## Differences From Laravel

- Relationships are typed: each names its resource class.
- An unknown include is a `400` response, as the standard requires, instead of being ignored.
- Relationships that happen to be loaded are not included by themselves; use `.Include(...)`.
- Validation and authentication errors keep the application's normal JSON format.
