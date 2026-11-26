namespace SampleApp.Database.Migrations;

[Migration("2026_11_26_000000_create_posts_table")]
public class CreatePostsTable : Migration
{
    public override void Up() => Schema.Create("posts", t =>
    {
        t.Id();
        t.ForeignId("user_id").Constrained().CascadeOnDelete();
        t.String("title");
        t.Text("body");
        t.Timestamps();
    });

    public override void Down() => Schema.DropIfExists("posts");
}
