using DotBlaze.Scout;

namespace SampleApp.Database.Migrations;

[Migration("2026_12_30_000001_create_scout_entries")]
public sealed class CreateScoutEntries : Migration
{
    public override void Up() => DatabaseIndex.CreateTable();
    public override void Down() => DatabaseIndex.DropTable();
}
