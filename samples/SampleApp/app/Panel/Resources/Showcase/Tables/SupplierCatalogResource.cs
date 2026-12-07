using DotBlaze.Panel.Resources.Pages;
using DotBlaze.Tables;
using DotBlaze.Tables.Columns;
using DotBlaze.Tables.Columns.Summarizers;
using DotBlaze.Tables.Filters;
using SampleApp.Models;

namespace SampleApp.Panel.Resources.Showcase.Tables;

/// <summary>
/// A table over custom data: the rows come from <c>Records(...)</c> (here a fixed list, in practice an API or a file)
/// instead of the database. Search, sort, filters, summaries and pagination run in memory.
/// </summary>
public sealed class SupplierCatalogResource : DotBlaze.Panel.Resources.Resource<CatalogProduct>
{
    public override string Slug => "supplier-catalog";
    public override string Label => "Supplier catalog";
    public override string ModelLabel => "Supplier item";
    public override string? NavigationGroup => "Showcase";
    public override int NavigationSort => 2;

    internal static readonly IReadOnlyList<CatalogProduct> Items =
    [
        new() { Id = 1, Name = "Copper cable 2m", Sku = "SUP-001", Category = "computers", Price = 4.5, Stock = 1200, Color = "#b45309", IsFeatured = true },
        new() { Id = 2, Name = "Bamboo stand", Sku = "SUP-002", Category = "home", Price = 18, Stock = 85, Color = "#65a30d" },
        new() { Id = 3, Name = "Foam ear tips", Sku = "SUP-003", Category = "audio", Price = 2.25, Stock = 5400, Color = "#0ea5e9" },
        new() { Id = 4, Name = "Silicone strap", Sku = "SUP-004", Category = "wearables", Price = 6, Stock = 640, Color = "#db2777", IsFeatured = true },
        new() { Id = 5, Name = "Carabiner set", Sku = "SUP-005", Category = "outdoor", Price = 9.9, Stock = 0, Color = "#16a34a" },
        new() { Id = 6, Name = "Thermal paste", Sku = "SUP-006", Category = "computers", Price = 7.5, Stock = 310, Color = "#71717a" },
        new() { Id = 7, Name = "Linen cover", Sku = "SUP-007", Category = "home", Price = 24, Stock = 42, Color = "#f59e0b" },
        new() { Id = 8, Name = "Spare battery", Sku = "SUP-008", Category = "wearables", Price = 12, Stock = 18, Color = "#a855f7" }
    ];

    public override Table<CatalogProduct> Table(Table<CatalogProduct> table) => table
        .Records(() => Items)
        .RecordActions()
        .Description("Rows from a custom data source (no database query).")
        .Columns(
            TextColumn.Make("Sku").Label("SKU").FontFamily("mono").Copyable().Sortable(),
            TextColumn.Make("Name").Searchable().Sortable().Summarize(Count.Make().Label("Items")),
            TextColumn.Make("Category").Badge().FormatStateUsing(state => CatalogProduct.Categories.GetValueOrDefault(state as string ?? "", "")).Sortable(),
            TextColumn.Make("Price").Money("EUR").Sortable().Summarize(Sum.Make().Money("EUR")),
            TextColumn.Make("Stock").Numeric().Sortable().Color(state => state is 0 ? "danger" : null).Summarize(Sum.Make()),
            IconColumn.Make("IsFeatured").Label("Featured").Boolean(),
            ColorColumn.Make("Color")
        )
        .Filters(
            SelectFilter.Make("Category").Options(CatalogProduct.Categories),
            Filter.Make("InStock").Label("In stock").Toggle().Records((records, _) => records.Where(r => ((CatalogProduct)r).Stock > 0))
        )
        .DefaultSort("Sku")
        .Paginated(5)
        .PaginationPageOptions(5, 10, Table<CatalogProduct>.AllRecords);

    public override IReadOnlyDictionary<string, PageRegistration> GetPages() => new Dictionary<string, PageRegistration>
    {
        ["index"] = Page.Route<ListSupplierCatalog>("/")
    };
}

public sealed class ListSupplierCatalog : ListRecords<SupplierCatalogResource>;
