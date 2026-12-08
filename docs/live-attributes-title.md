# Page Titles

**DotBlaze has no `[Title]` Live attribute.** Set the initial document title in the page/layout. A Live component update replaces its own fragment, not the document's `<head>`.

- [Set the Page Title](#set-the-page-title)
- [Change It from an Action](#change-it-from-an-action)
- [Behavior and Limits](#behavior-and-limits)
- [Related Documentation](#related-documentation)

<a name="set-the-page-title"></a>
## Set the Page Title

In a Blade layout:

```html
<head>
    <title>@yield('title', 'My App')</title>
    {{ Live.Scripts() }}
</head>
```

In the ordinary page containing the component:

```html
@extends('layouts.app')
@section('title', 'Post search')
@section('content')
    <live:post-search />
@endsection
```

This title is returned with the full document, including during `live:navigate` page navigation.

<a name="change-it-from-an-action"></a>
## Change It from an Action

For an application that genuinely needs action-driven titles, use an explicit event and browser code:

```csharp
public void ShowSummary()
{
    Dispatch("page-title-changed", new { title = "Search summary — My App" });
}
```

Register the handler once in an external application script loaded by the layout:

```javascript
window.addEventListener("page-title-changed", event => {
    if (typeof event.detail?.title === "string") {
        document.title = event.detail.title;
    }
});
```

`Dispatch` forwards its data as the window event's detail. Assigning `document.title` treats the title as text; do not use `innerHTML` to build head content from event data.

<a name="behavior-and-limits"></a>
## Behavior and Limits

This event convention belongs to your application, not a built-in title effect. Reloading the page returns to the server-rendered title. Multiple components can compete to set a global title, so pick one owner. Do not register the same global listener in every component view: component scripts do not rerun on morphs, and page-navigation inline scripts can otherwise accumulate listeners.

Use a meaningful initial title for accessibility and no-JavaScript use. A component `View` override or property named `Title` does not automatically affect the page title.

<a name="related-documentation"></a>
## Related Documentation

[Events](live.md#events) · [Page navigation](live.md#navigation) · [JavaScript API](live.md#javascript-api) · [Layout guide](live-attributes-layout.md)
