using DotBlaze.Actions;
using DotBlaze.Panel.Resources.Pages;
using DotBlaze.Tables;
using DotBlaze.Tables.Columns;
using DotBlaze.Tables.Columns.Layout;
using DotBlaze.Tables.Filters;
using SampleApp.Models;

namespace SampleApp.Panel.Resources.Showcase.Tables;
using Schema = DotBlaze.Schemas.Schema;

/// <summary>The same products as cards: a content layout (Split / Stack / Panel) in a responsive grid, with filters above the content.</summary>
public sealed class ProductGalleryResource : DotBlaze.Panel.Resources.Resource<CatalogProduct>
{
    public override string Slug => "product-gallery";
    public override string Label => "Product gallery";
    public override string ModelLabel => "Product";
    public override string? NavigationGroup => "Showcase";
    public override int NavigationSort => 1;
    public override Query<CatalogProduct> GetQuery() => CatalogProduct.Where(p => p.UserId == (long)Auth.Id()!);
    protected override CatalogProduct NewModel() => new() { UserId = (long)Auth.Id()! };
    public override Schema Form(Schema schema) => ProductResource.ProductForm(schema);

    public override Table<CatalogProduct> Table(Table<CatalogProduct> table) => table
        .Columns(
            Split.Make(
                ImageColumn.Make("Image").Label("").Circular().ImageSize(48).Grow(false),
                Stack.Make(
                    TextColumn.Make("Name").Weight("bold").Searchable().Sortable(),
                    TextColumn.Make("Sku").Label("SKU").FontFamily("mono").Size("xs").Color("gray")
                ),
                TextColumn.Make("Price").Money("USD").Sortable().AlignEnd()
            ),
            DotBlaze.Tables.Columns.Layout.Panel.Make(
                Stack.Make(
                    TextColumn.Make("Description").Markdown().Size("sm").Color("gray"),
                    TextColumn.Make("Tags").Badge().Separator(",")
                )
            ).Collapsible()
        )
        .ContentGrid(md: 2, xl: 3)
        .Filters([
            SelectFilter.Make("Category").Options(CatalogProduct.Categories),
            TernaryFilter.Make("IsFeatured").Label("Featured")
        ], FiltersLayout.AboveContentCollapsible)
        .DeferFilters()
        .RecordActions(EditAction.Make())
        .RecordUrl(product => $"/admin/products/{product.Id}/edit")
        .PaginationPageOptions(6, 12, 24)
        .EmptyStateDescription("Seed the demo catalog from the Products page.");

    public override IReadOnlyDictionary<string, PageRegistration> GetPages() => new Dictionary<string, PageRegistration>
    {
        ["index"] = Page.Route<ListProductGallery>("/"),
        ["edit"] = Page.Route<EditProductGalleryItem>("/{record}/edit")
    };
}

public sealed class ListProductGallery : ListRecords<ProductGalleryResource>;
public sealed class EditProductGalleryItem : EditRecord<ProductGalleryResource>;
