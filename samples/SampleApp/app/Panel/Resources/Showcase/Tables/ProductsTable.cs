using DotBlaze.Actions;
using DotBlaze.Forms.Components;
using DotBlaze.Tables;
using DotBlaze.Tables.Columns;
using DotBlaze.Tables.Columns.Summarizers;
using DotBlaze.Tables.Filters;
using DotBlaze.Tables.Grouping;
using SampleApp.Database.Seeders;
using SampleApp.Models;

namespace SampleApp.Panel.Resources.Showcase.Tables;

public static class ProductsTable
{
    static string? CategoryColor(object? state) => (state as string) switch
    {
        "audio" => "info", "computers" => "primary", "home" => "warning", "outdoor" => "success", _ => "gray"
    };
    static string? CategoryIcon(object? state) => (state as string) switch
    {
        "audio" => "heroicon-m-musical-note", "computers" => "heroicon-m-computer-desktop", "home" => "heroicon-m-home", _ => null
    };

    public static Table<CatalogProduct> Configure(Table<CatalogProduct> table) => table
        .Heading("Catalog")
        .Description("Every column type, filter layout, summary and grouping option in one table.")
        .Columns(
            ImageColumn.Make("Image").Label("").Circular().ImageSize(36).Toggleable(),
            TextColumn.Make("Name").Searchable().Sortable().Weight("medium")
                .Description(record => ((CatalogProduct)record).Sku),
            TextColumn.Make("Sku").Label("SKU").Searchable(isIndividual: true, isGlobal: false).Copyable().FontFamily("mono")
                .Toggleable(isToggledHiddenByDefault: true),
            TextColumn.Make("Category").Badge().Color(CategoryColor).Icon(CategoryIcon)
                .FormatStateUsing(state => CatalogProduct.Categories.GetValueOrDefault(state as string ?? "", state as string ?? ""))
                .Sortable().Searchable(isIndividual: true, isGlobal: false),
            SelectColumn.Make("Status").Options(CatalogProduct.Statuses).SelectablePlaceholder(null).Sortable(),
            TextColumn.Make("Price").Money("USD").Sortable().AlignEnd()
                .Summarize(Sum.Make().Money("USD"), Average.Make().Label("Avg").Money("USD")),
            TextInputColumn.Make("Stock").Numeric().Rules("required", "integer", "min:0", "max:100000").Sortable().Width("7rem")
                .Summarize(Sum.Make().Label("In stock")),
            TextColumn.Make("Rating").Numeric(1).Suffix(" ★").Placeholder("No rating").Sortable().AlignCenter()
                .Color(state => state is double rating && rating >= 4.5 ? "success" : null)
                .Summarize(Average.Make().Numeric(2), DotBlaze.Tables.Columns.Summarizers.Range.Make().Numeric(1)),
            ToggleColumn.Make("IsVisible").Label("Visible"),
            CheckboxColumn.Make("IsFeatured").Label("Featured").Toggleable(),
            IconColumn.Make("InStock").Label("In stock").State(record => ((CatalogProduct)record).Stock > 0).Boolean()
                .Tooltip(record => ((CatalogProduct)record).Stock > 0 ? $"{((CatalogProduct)record).Stock} available" : "Sold out").AlignCenter(),
            ColorColumn.Make("Color").Copyable().Toggleable(),
            TextColumn.Make("Tags").Badge().Separator(",").LimitList(3).Toggleable(),
            ImageColumn.Make("TagImages").Label("Tag avatars").Circular().Stacked().Limit(3).LimitedRemainingText().ImageSize(24)
                .Toggleable(isToggledHiddenByDefault: true),
            TextColumn.Make("Description").Markdown().Limit(80).Wrap().Toggleable(isToggledHiddenByDefault: true),
            TextColumn.Make("PublishedAt").Label("Published").Since().Tooltip(record => ((CatalogProduct)record).PublishedAt?.ToString("u"))
                .Placeholder("Not published").Sortable().Toggleable(),
            TextColumn.Make("CreatedAt").Label("Created").DateTime().Sortable().Toggleable(isToggledHiddenByDefault: true)
        )
        .Filters(
            SelectFilter.Make("Category").Options(CatalogProduct.Categories).Multiple().Searchable(),
            SelectFilter.Make("Status").Options(CatalogProduct.Statuses),
            TernaryFilter.Make("IsVisible").Label("Visibility").TrueLabel("Visible only").FalseLabel("Hidden only"),
            TernaryFilter.Make("Rating").Label("Has rating").Nullable(),
            Filter.Make("IsFeatured").Label("Featured only").Toggle(),
            Filter.Make("LowStock").Label("Low stock (< 10)").Checkbox().Query<CatalogProduct>(query => query.Where(p => p.Stock < 10)),
            Filter.Make("PriceRange").Label("Price range").Columns(2)
                .Schema(TextInput.Make("MinPrice").Label("Min price").Numeric(), TextInput.Make("MaxPrice").Label("Max price").Numeric())
                .Query<CatalogProduct>((query, data) =>
                {
                    if (double.TryParse(data.GetValueOrDefault("MinPrice"), System.Globalization.CultureInfo.InvariantCulture, out var min)) query = query.Where(p => p.Price >= min);
                    if (double.TryParse(data.GetValueOrDefault("MaxPrice"), System.Globalization.CultureInfo.InvariantCulture, out var max)) query = query.Where(p => p.Price <= max);
                    return query;
                })
                .IndicateUsing(data => new[]
                {
                    data.GetValueOrDefault("MinPrice") is { Length: > 0 } min ? $"Price from {min}" : null,
                    data.GetValueOrDefault("MaxPrice") is { Length: > 0 } max ? $"Price to {max}" : null
                }.OfType<string>().ToArray()),
            Filter.Make("PublishedAfter").Label("Published after")
                .Schema(DatePicker.Make("PublishedFrom").Label("Published from"))
                .Query<CatalogProduct>((query, data) => DateTime.TryParse(data.GetValueOrDefault("PublishedFrom"), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var from)
                    ? query.Where(p => p.PublishedAt >= from) : query),
            QueryBuilder.Make().Constraints(
                TextConstraint.Make("Name"),
                TextConstraint.Make("Sku").Label("SKU"),
                NumberConstraint.Make("Price"),
                NumberConstraint.Make("Stock"),
                DateConstraint.Make("PublishedAt").Label("Published at"),
                BooleanConstraint.Make("IsFeatured").Label("Featured"),
                SelectConstraint.Make("Category").Options(CatalogProduct.Categories)
            ).ColumnSpanFull()
        )
        .FiltersFormColumns(2)
        .Groups(
            Group.Make("Category").Collapsible().GetTitleFromRecordUsing(record => CatalogProduct.Categories.GetValueOrDefault(((CatalogProduct)record).Category)),
            Group.Make("Status").Collapsible().GetTitleFromRecordUsing(record => CatalogProduct.Statuses.GetValueOrDefault(((CatalogProduct)record).Status)),
            Group.Make("PublishedAt").Label("Published date").Date()
        )
        .RecordActions(EditAction.Make(), DeleteAction.Make())
        .ToolbarActions(CreateAction.Make(), DeleteBulkAction.Make())
        .EmptyStateHeading("No products yet")
        .EmptyStateDescription("Seed the demo catalog to explore every table feature.")
        .EmptyStateIcon("heroicon-o-shopping-bag")
        .EmptyStateActions(
            DotBlaze.Actions.Action.Make("seed").Label("Seed demo products").Icon("heroicon-m-sparkles")
                .Handle((_, _) => CatalogProductSeeder.Seed((long)Auth.Id()!)),
            CreateAction.Make())
        .Striped()
        .Paginated(10)
        .PaginationPageOptions(10, 25, 50, Table<CatalogProduct>.AllRecords)
        .DefaultSort("Name")
        .RecordClasses(product => product.Stock == 0 ? "fi-ta-row-muted" : null)
        .ModifyQueryUsing(query => query.Where(p => p.Name != ""));
}
