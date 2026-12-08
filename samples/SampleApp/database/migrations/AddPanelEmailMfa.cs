namespace SampleApp.Database.Migrations;

[Migration("2026_12_08_000000_add_panel_email_mfa")]
public class AddPanelEmailMfa : Migration
{
    public override void Up() => Schema.Table("users", table => table.Boolean("panel_email_mfa_enabled").Default(false));
    public override void Down() => Schema.Table("users", table => table.DropColumn("panel_email_mfa_enabled"));
}
