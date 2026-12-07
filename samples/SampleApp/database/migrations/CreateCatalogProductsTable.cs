namespace SampleApp.Database.Migrations;

[Migration("2026_12_07_000100_create_catalog_products_table")]
public class CreateCatalogProductsTable : Migration
{
    public override void Up() => Schema.Create("catalog_products", t =>
    {
        t.Id();
        t.ForeignId("user_id").Constrained().CascadeOnDelete();
        t.String("name");
        t.String("sku", 64);
        t.String("category", 64);
        t.String("status", 32).Default("draft");
        t.Double("price").Default(0);
        t.Integer("stock").Default(0);
        t.Double("rating").Nullable();
        t.Boolean("is_featured").Default(false);
        t.Boolean("is_visible").Default(true);
        t.String("color", 32).Nullable();
        t.String("tags", 500).Default("");
        t.Text("description");
        t.DateTime("published_at").Nullable();
        t.Timestamps();
    });

    public override void Down() => Schema.DropIfExists("catalog_products");
}
