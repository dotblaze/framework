# Custom components

Use a view-backed component when the layout needs custom markup.

`View.Make("/Views/Panel/Promo.blade.html", data)` renders your own Blade view; its model is the panel's
`ComponentView` (`Model.Component`, `Model.Schema.Record`, `Model.Schema.Values`, `Model.Component.ViewDataValues`).

A custom component subclasses `DotBlaze.Schemas.Component` and either sets its view in the constructor or adds
`/Views/Panel/Components/{TypeName}.blade.html` to your app (found by type name, then base types):

```csharp
public sealed class RatingStars : DotBlaze.Schemas.Component
{
    public int Stars { get; private set; } = 4;
    RatingStars() { this.View("panel.rating-stars"); }
    public static RatingStars Make(int stars = 4) => new() { Stars = stars };
}
```

```html
@model DotBlaze.Panel.ComponentView
@csharp var rating = (RatingStars)Model.Component; @endcsharp
<div>@for (var i = 1; i <= 5; i++)  {{ DotBlaze.Panel.PanelIcons.Svg(i <= rating.Stars ? "s-star" : "o-star") }} @endfor </div>
```

Layouts render their children with `PanelViews.Schema(Html, Model.Children(children, columns))`; use
`SchemaViews.GridStart(columns)` for the grid markup. See `samples/SampleApp/app/Panel/Resources/Showcase/Schemas`.

Colors are palette names (`primary`, `gray`, `success`, `danger`, `warning`, `info` or any registered with
`Panel.Colors(...)`); components use the `.fi-color-{name}` class. Dark mode styles use `:where(.dark)`.

[View SchemaDemoResource.cs in SampleApp](https://github.com/dotblaze/framework/blob/1.x/samples/SampleApp/app/Panel/Resources/Showcase/Schemas/SchemaDemoResource.cs)
