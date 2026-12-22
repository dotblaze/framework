# Nested resources

Use a nested resource when related records need full create/edit/view pages instead of relation-manager modals.
A parent resource supplies the relationship; its relation manager or relation page supplies the child list.
The child resource supplies its forms, infolist, table, labels and policies.

## Register the child and parent

```csharp
public sealed class LessonResource : Resource<Lesson>
{
    public override Type? ParentResource => typeof(CourseResource);
    public override Schema Form(Schema schema) => LessonForm.Configure(schema);
    public override Table<Lesson> Table(Table<Lesson> table) => LessonsTable.Configure(table);

    public override IReadOnlyDictionary<string, PageRegistration> GetPages() => new Dictionary<string, PageRegistration>
    {
        ["create"] = Page.Route<CreateRecord<LessonResource>>("/create"),
        ["edit"] = Page.Route<EditRecord<LessonResource>>("/{record}/edit"),
        ["view"] = Page.Route<ViewRecord<LessonResource>>("/{record}")
    };
}

panel.Resources(typeof(CourseResource), typeof(LessonResource));
// DiscoverResources() also discovers nested resources.
```

For slugs `courses` and `lessons`, the edit URL is `/admin/courses/12/lessons/34/edit`.
Nested resources do not appear as independent sidebar items. Their list URL returns to the parent relation page
or relation manager; a separate child index page is not needed. Multiple ancestor levels are supported.

To generate the child resource, build the model and parent resource first:

```bash
dotnet run -- make:panel-resource Lesson --nested --parent=CourseResource --generate --view
```

Unlike Filament's interactive generator, supply the parent explicitly. The generated resource has no list page;
register a relation manager or relation page as below.

## Connect a relation manager

```csharp
public sealed class LessonsRelationManager : RelationManager<Course, Lesson>
{
    public override string Relationship => "Lessons";
    public override Type? RelatedResource => typeof(LessonResource);
}
```

`RelatedResource` reuses the child resource's form, infolist, table, labels and default action authorization.
Create/edit/view actions link to its full pages when those pages are registered. Existing managers without
`RelatedResource` keep their modal behavior. You may still override the manager's form/table configuration.

The relation table **does not use the child resource's `GetQuery()`**. It queries the relationship using the manager's
query; override the manager's `GetQuery()` to add list constraints. Full child pages use both the child's query
and the parent relationship scope.

Register managers with stable relationship keys when the nested index should return to an embedded manager:

```csharp
public override IReadOnlyDictionary<string, Type> GetRelationManagers() => new Dictionary<string, Type>
{
    ["Lessons"] = typeof(LessonsRelationManager)
};
```

The existing `GetRelations()` list remains supported; its default keys are manager class names.

## Use a relation page instead

```csharp
public sealed class ManageCourseLessons : ManageRelatedRecords<CourseResource, LessonsRelationManager>;

// On CourseResource, alongside its existing pages:
["lessons"] = Page.Route<ManageCourseLessons>("/{record}/lessons")
```

This shows the relation table on its own page rather than under the parent's edit/view form.
The nested resource index URL selects the parent relation page whose key is the kebab-cased relationship name.

## Customize relationships and the return page

When there is one mapped collection targeting the child model, it is inferred. If there are several, or you
want explicit configuration, override the registration instead of `ParentResource`:

```csharp
public override ParentResourceRegistration? GetParentResourceRegistration() =>
    ParentResourceRegistration.Make<CourseResource>()
        .Relationship("Lessons")
        .InverseRelationship("Course")
        .Page("manage-lessons");
```

Relationship names are mapped C# property names. `InverseRelationship()` validates that the selected collection
has the expected inverse navigation. `Page()` chooses a custom parent relation-page key, for example:

```csharp
["manage-lessons"] = Page.Route<ManageCourseLessons>("/{record}/lessons")
```

If the relation page does not exist, the index URL falls back to the parent's view, edit, then index page.
For view/edit it includes `?relation=Lessons`, so keyed managers can be selected. Save/delete redirects and
breadcrumbs use this same index URL.

## Authorization and ownership

- The child and **every ancestor resource** must allow `CanView()` (by default the model policy's `viewAny`).
- These checks run again on Live hydration and queued transfer execution, not just the initial GET.
- Every parent record in the URL must allow `CanViewRecord()` (by default the model policy's `view`). This also applies to
  relation managers with a `RelatedResource`.
- Child operations use the child's policy: editing a lesson requires its update permission and permission to **view** the
  course, **not** to update it.
- To let nested resources answer for their own records only, override `CanAccessAsParent` in the parent resource:

  ```csharp
  protected override Task<bool> CanAccessAsParent(Course record) => Task.FromResult(true);
  ```

  Before this check existed, nested pages opened without the parent's `view` permission. If they now answer 403, allow
  `view` in the parent's policy or use this override.
- Every record must belong to the relationship chain in the URL. A valid child ID under the wrong parent is not found.
- Parent IDs are locked Live state. The complete chain is reloaded; reparenting a record invalidates old page access.
- Has-many creates/updates assign the parent foreign key on the server. A submitted foreign key cannot move a child.
- Inverse many-to-many creates attach the new child to its parent. Queries remain scoped to that pivot relationship.
- Tenant scoping is inherited from the ancestor chain; the root resource retains its usual tenant scope.

Relationships require mapped collections and single-column keys, as existing relation managers do. Do not bypass
scoping in custom action handlers or column callbacks: application-written callbacks are responsible for their own
additional queries and writes.

## SampleApp

Open **Nested resources → Authors** at `/admin/authors` after signing in with a verified account.
The sample deliberately exposes only the current user's author record and posts.

- **Manage posts** opens `/admin/authors/{author}/posts`, a standalone relation page.
- Editing the author also shows an embedded posts manager.
- Create/edit/view links open `/admin/authors/{author}/author-posts/...`.
- Saving a nested post returns to the configured `manage-posts` relation page.

See `app/Panel/Resources/Authors/AuthorResource.cs` and `AuthorPostResource.cs`. They reuse the existing User/Post
models and post schemas/table; no additional migration is required.

For small child forms embedded inside a parent form, [relationship repeaters](panel-forms-repeater.md) remain an alternative.
