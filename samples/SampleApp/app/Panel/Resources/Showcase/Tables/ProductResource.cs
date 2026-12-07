using DotBlaze.Forms.Components;
using DotBlaze.Panel.Resources.Pages;
using DotBlaze.Tables;
using SampleApp.Models;

namespace SampleApp.Panel.Resources.Showcase.Tables;
using Schema = DotBlaze.Schemas.Schema;

/// <summary>The table showcase: every column type, filters, summaries, grouping and an empty state that seeds demo data.</summary>
public sealed class ProductResource : DotBlaze.Panel.Resources.Resource<CatalogProduct>
{
    public override string Slug => "products";
    public override string Label => "Products";
    public override string? NavigationGroup => "Showcase";
    public override Table<CatalogProduct> Table(Table<CatalogProduct> table) => ProductsTable.Configure(table);
    public override Query<CatalogProduct> GetQuery() => CatalogProduct.Where(p => p.UserId == (long)Auth.Id()!);
    protected override CatalogProduct NewModel() => new() { UserId = (long)Auth.Id()! };
    public override Schema Form(Schema schema) => ProductForm(schema);

    internal static Schema ProductForm(Schema schema) => schema.Components(
        TextInput.Make("Name").Required().MaxLength(255),
        TextInput.Make("Sku").Label("SKU").Required().MaxLength(64),
        Select.Make("Category").Options(CatalogProduct.Categories).Required(),
        Select.Make("Status").Options(CatalogProduct.Statuses).Required(),
        TextInput.Make("Price").Numeric().Required(),
        TextInput.Make("Stock").Numeric().Required(),
        TextInput.Make("Color").MaxLength(32),
        TextInput.Make("Tags").MaxLength(500),
        Textarea.Make("Description").MaxLength(2000)
    );

    public override IReadOnlyDictionary<string, PageRegistration> GetPages() => new Dictionary<string, PageRegistration>
    {
        ["index"] = Page.Route<ListProducts>("/"),
        ["create"] = Page.Route<CreateProduct>("/create"),
        ["edit"] = Page.Route<EditProduct>("/{record}/edit")
    };
}

public sealed class ListProducts : ListRecords<ProductResource>;
public sealed class CreateProduct : CreateRecord<ProductResource>;
public sealed class EditProduct : EditRecord<ProductResource>;
