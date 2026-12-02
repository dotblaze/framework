namespace SampleApp.Database.Migrations;

[Migration("2026_12_02_000001_add_panel_relations_to_posts")]
public class AddPanelRelationsToPosts : Migration
{
    public override void Up()
    {
        // MySQL requires expression defaults for TEXT; parentheses also work on the other providers.
        Schema.Table("posts", t => t.Text("links").DefaultSql("('[]')"));
        // Keep pivot cleanup on both parent keys without two user -> post_tag cascade paths.
        // Tags must be removed explicitly before their owner is deleted.
        Schema.Create("tags", t => { t.Id(); t.ForeignId("user_id").Constrained(); t.String("name"); });
        Schema.Create("post_tag", t =>
        {
            t.ForeignId("post_id").Constrained().CascadeOnDelete();
            t.ForeignId("tag_id").Constrained().CascadeOnDelete();
            t.Primary("post_id", "tag_id");
        });
    }
    public override void Down()
    {
        Schema.DropIfExists("post_tag"); Schema.DropIfExists("tags");
        Schema.Table("posts", t => t.DropColumn("links"));
    }
}
