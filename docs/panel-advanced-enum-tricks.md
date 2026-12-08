# Enum tricks

Use the enum overload on an option field to keep selectable values in sync with a domain enum.

```csharp
public enum PostStatus { Draft, InReview, Published }

// Inside the form schema
Select.Make("Status").Options<PostStatus>().Required();
```

The stored keys are enum names. `InReview` appears as “In Review”. For translated or editorial labels, pass a dictionary explicitly. Keep the keys stable when renaming labels so existing records still match an option.

```csharp
Select.Make("Status").Options(new Dictionary<string, string>
{
    [nameof(PostStatus.Draft)] = "Work in progress",
    [nameof(PostStatus.Published)] = "Available to readers",
});
```
