namespace DotBlaze.Tests;

[Migration("2026_12_01_000001_create_prunable_tables")]
public class CreatePrunableTables : Migration
{
    public override void Up()
    {
        Schema.Create("old_uploads", t => { t.Id(); t.String("path"); t.Integer("age"); t.Text("note").Nullable(); t.Text("tags").Nullable(); t.SoftDeletes(); });
        Schema.Create("old_visits", t => { t.Id(); t.Integer("age"); });
    }

    public override void Down() { Schema.DropIfExists("old_visits"); Schema.DropIfExists("old_uploads"); }
}

public class OldUpload : Model<OldUpload>, ISoftDeletes, IPrunable<OldUpload>
{
    public static List<string> Removed { get; } = [];
    public long Id { get; set; }
    [Fillable] public string Path { get; set; } = "";
    [Fillable] public int Age { get; set; }
    [Fillable, Cast(typeof(Encrypted))] public string? Note { get; set; }
    [Fillable, Cast(typeof(Encrypted<List<string>>))] public List<string> Tags { get; set; } = [];
    public DateTime? DeletedAt { get; set; }

    public Query<OldUpload> Prunable() => Where(u => u.Age > 30);
    public Task Pruning()
    {
        if (Path == "locked") throw new IOException("in use");
        Removed.Add(Path);
        return Task.CompletedTask;
    }
}

public class OldVisit : Model<OldVisit>, IMassPrunable<OldVisit>
{
    public long Id { get; set; }
    [Fillable] public int Age { get; set; }
    public Query<OldVisit> Prunable() => Where(v => v.Age > 30);
}

[Collection("database")]
public class PrunableTest
{
    [Fact]
    public async Task Model_prune_deletes_old_rows()
    {
        var app = await TestApp.Create();
        OldUpload.Removed.Clear();
        await app.Run(async () =>
        {
            foreach (var (path, age) in new[] { ("a", 40), ("b", 50), ("locked", 60), ("c", 70), ("new", 1) }) await OldUpload.Create(new { Path = path, Age = age });
            await (await OldUpload.Where(u => u.Path == "b").FirstOrFail()).Delete();
            foreach (var age in new[] { 1, 31, 99 }) await OldVisit.Create(new { Age = age });
        });

        Assert.Equal(0, await Commands.Run(app.Services, ["model:prune", "--pretend"]));
        Assert.Equal(1, await Commands.Run(app.Services, ["model:prune", "--model=Author"]));
        Assert.Equal(1, await Commands.Run(app.Services, ["model:prune", "--model=OldVisit", "--except=OldUpload"]));
        Assert.Empty(OldUpload.Removed);

        Assert.Equal(0, await Commands.Run(app.Services, ["model:prune", "--model=OldVisit"]));
        await app.Run(async () =>
        {
            Assert.Equal(1, await OldVisit.Query().Count());
            Assert.Equal(5, await OldUpload.WithTrashed().Count());
        });

        // One model fails: the others are deleted, also the soft-deleted one, and the command says so.
        Assert.Equal(1, await Commands.Run(app.Services, ["model:prune", "--chunk=2", "--except=OldVisit"]));
        await app.Run(async () => Assert.Equal(["locked", "new"], (await OldUpload.WithTrashed().Get()).Select(u => u.Path).Order()));
        Assert.Equal(["a", "b", "c"], OldUpload.Removed);
    }

    [Fact]
    public async Task Encrypted_casts_store_unreadable_text()
    {
        var app = await TestApp.Create();
        await app.Run(async () => await OldUpload.Create(new { Path = "x", Note = "secret note", Tags = new List<string> { "one" } }));
        var stored = await app.Run(() => DB.Table("old_uploads").First());
        Assert.DoesNotContain("secret", stored!["note"]!.ToString());
        Assert.DoesNotContain("one", stored["tags"]!.ToString());

        await app.Run(async () =>
        {
            var upload = await OldUpload.Query().FirstOrFail();
            Assert.Equal("secret note", upload.Note);
            Assert.False(upload.IsDirty());
            upload.Tags.Add("two");   // changed in place
            Assert.True(upload.IsDirty());
            await upload.Save();
        });
        await app.Run(async () =>
        {
            var upload = await OldUpload.Query().FirstOrFail();
            Assert.Equal(["one", "two"], upload.Tags);
            upload.Note = null;
            await upload.Save();
        });
        await app.Run(async () =>
        {
            Assert.Null((await DB.Table("old_uploads").First())!["note"]);
            await DB.Table("old_uploads").Update(new { note = "not encrypted" });
            await Assert.ThrowsAnyAsync<DecryptException>(() => OldUpload.Query().First());
        });
    }
}
