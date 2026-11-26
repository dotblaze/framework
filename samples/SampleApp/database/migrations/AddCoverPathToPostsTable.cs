namespace SampleApp.Database.Migrations;

[Migration("2026_11_26_000001_add_cover_path_to_posts_table")]
public class AddCoverPathToPostsTable : Migration
{
    public override void Up() => Schema.Table("posts", t => t.String("cover_path").Nullable());

    public override void Down() => Schema.Table("posts", t => t.DropColumn("cover_path"));
}
