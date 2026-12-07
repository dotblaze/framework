namespace SampleApp.Database.Migrations;

[Migration("2026_12_07_000001_create_form_showcases_table")]
public class CreateFormShowcasesTable : Migration
{
    public override void Up() => Schema.Create("form_showcases", t =>
    {
        t.Id();
        t.ForeignId("user_id").Constrained().CascadeOnDelete();
        t.String("name").Unique();
        t.String("email").Nullable();
        t.String("website").Nullable();
        t.String("phone").Nullable();
        t.String("sku").Nullable();
        t.Decimal("price", 10, 2).Nullable();
        t.Integer("quantity").Nullable();
        t.Text("description").Nullable();
        t.String("reference").Nullable();
        t.String("category").Nullable();
        t.Text("technologies").DefaultSql("('[]')");
        t.String("country").Nullable();
        t.Boolean("is_featured").Default(false);
        t.Boolean("is_active").Default(false);
        t.Text("features").DefaultSql("('[]')");
        t.String("plan").Nullable();
        t.String("status").Nullable();
        t.Text("channels").DefaultSql("('[]')");
        t.Date("release_date").Nullable();
        t.DateTime("publish_at").Nullable();
        t.String("opens_at").Nullable();
        t.Text("content").Nullable();
        t.Text("notes").Nullable();
        t.Text("snippet").Nullable();
        t.Text("tags").DefaultSql("('[]')");
        t.String("keywords").Nullable();
        t.Text("meta").DefaultSql("('{}')");
        t.Text("links").DefaultSql("('[]')");
        t.Text("blocks").DefaultSql("('[]')");
        t.String("cover").Nullable();
        t.Text("attachments").DefaultSql("('[]')");
        t.String("color").Nullable();
        t.String("accent").Nullable();
        t.Integer("rating").Default(0);
        t.Text("price_range").DefaultSql("('[]')");
        t.Integer("stars").Default(0);
        t.Timestamps();
    });

    public override void Down() => Schema.DropIfExists("form_showcases");
}
