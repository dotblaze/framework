using System.Reflection;
using Microsoft.EntityFrameworkCore.Metadata;

namespace DotBlaze.Panel.Commands;

public sealed class MakeResourceCommand(AppAssembly app, DatabaseManager database) : GeneratorCommand
{
    public override string Signature => "make:panel-resource {name} {--generate} {--view} {--nested} {--parent= : Parent resource class for --nested} {--f|force}";
    public override string Description => "Create a resource, schemas, table and pages from an existing model.";
    public override Task<int> Handle() => GenerateFiles((root, name) =>
    {
        var model = app.Types(typeof(Model<>)).SingleOrDefault(t => t.Name == name && !t.ContainsGenericParameters)
            ?? throw new InvalidOperationException($"Model {name} was not found. Create and build the model first.");
        var parent = Flag("nested") ? app.Types(typeof(Resource)).SingleOrDefault(t => t.Name == Option("parent") || t.FullName == Option("parent"))
            ?? throw new InvalidOperationException("Use --nested --parent=ParentResource with an existing, built resource.") : null;
        var plural = name.EndsWith('s') ? name + "es" : name + "s";
        var ns = root + ".Panel.Resources." + plural;
        var directory = "app/Panel/Resources/" + plural;
        var properties = Flag("generate") ? database.Context(model.GetCustomAttribute<ConnectionAttribute>()?.Name).Model.FindEntityType(model)!.GetProperties()
            .Where(p => !p.IsPrimaryKey() && !p.IsForeignKey() && p.ValueGenerated == ValueGenerated.Never && p.PropertyInfo?.SetMethod?.IsPublic == true
                && p.PropertyInfo.IsDefined(typeof(FillableAttribute)) && !p.PropertyInfo.IsDefined(typeof(HiddenAttribute)) && !p.PropertyInfo.IsDefined(typeof(GuardedAttribute))).ToArray() : [];
        var fields = properties.Select(Field).Where(f => f is not null).ToArray();
        var columns = properties.Where(p => p.ClrType == typeof(string)).Select(p => $"TextColumn.Make(\"{p.Name}\").Searchable().Sortable()").ToArray();
        var files = new Dictionary<string, string>
        {
            [$"{directory}/{name}Resource.cs"] = $$"""
                using DotBlaze.Panel.Resources;
                using DotBlaze.Panel.Resources.Pages;
                using DotBlaze.Tables;
                using {{model.Namespace}};
                using {{ns}}.Pages;
                using {{ns}}.Schemas;
                using {{ns}}.Tables;

                namespace {{ns}};
                using Schema = global::DotBlaze.Schemas.Schema;

                public sealed class {{name}}Resource : global::DotBlaze.Panel.Resources.Resource<{{name}}>
                {
                    {{(parent is not null ? $"public override Type? ParentResource => typeof(global::{parent.FullName});" : "")}}
                    public override Schema Form(Schema schema) => {{name}}Form.Configure(schema);
                    public override Table<{{name}}> Table(Table<{{name}}> table) => {{plural}}Table.Configure(table);
                    {{(Flag("view") ? $"public override Schema Infolist(Schema schema) => {name}Infolist.Configure(schema);" : "")}}
                    // Scope this query to records the current user may access; define model policies before granting panel access.
                    public override DotBlaze.Query<{{name}}> GetQuery() => {{name}}.Query();
                    public override IReadOnlyDictionary<string, PageRegistration> GetPages() => new Dictionary<string, PageRegistration>
                    {
                        {{(parent is null ? $"[\"index\"] = Page.Route<List{plural}>(\"/\")," : "")}}
                        ["create"] = Page.Route<Create{{name}}>("/create"),
                        ["edit"] = Page.Route<Edit{{name}}>("/{record}/edit"),
                        {{(Flag("view") ? $"[\"view\"] = Page.Route<View{name}>(\"/{{record}}\")," : "")}}
                    };
                }
                """,
            [$"{directory}/Schemas/{name}Form.cs"] = $$"""
                using DotBlaze.Forms.Components;

                namespace {{ns}}.Schemas;
                using Schema = global::DotBlaze.Schemas.Schema;

                public static class {{name}}Form
                {
                    public static Schema Configure(Schema schema) => schema.Components(
                        {{string.Join(",\n        ", fields)}}
                    );
                }
                """,
            [$"{directory}/Tables/{plural}Table.cs"] = $$"""
                using DotBlaze.Actions;
                using DotBlaze.Tables;
                using DotBlaze.Tables.Columns;
                using {{model.Namespace}};

                namespace {{ns}}.Tables;

                public static class {{plural}}Table
                {
                    public static Table<{{name}}> Configure(Table<{{name}}> table) => table
                        .Columns({{string.Join(", ", columns)}})
                        .RecordActions({{(Flag("view") ? "ViewAction.Make(), " : "")}}EditAction.Make(), DeleteAction.Make())
                        .ToolbarActions(DeleteBulkAction.Make());
                }
                """
        };
        foreach (var (prefix, baseClass) in new[] { ("List", "ListRecords"), ("Create", "CreateRecord"), ("Edit", "EditRecord"), ("View", "ViewRecord") })
        {
            if (prefix == "View" && !Flag("view") || prefix == "List" && parent is not null) continue;
            var className = prefix + (prefix == "List" ? plural : name);
            files[$"{directory}/Pages/{className}.cs"] = $$"""
                using DotBlaze.Panel.Resources.Pages;

                namespace {{ns}}.Pages;

                public sealed class {{className}} : {{baseClass}}<{{name}}Resource>;
                """;
        }
        if (Flag("view")) files[$"{directory}/Schemas/{name}Infolist.cs"] = $$"""
            using DotBlaze.Infolists.Components;

            namespace {{ns}}.Schemas;
            using Schema = global::DotBlaze.Schemas.Schema;

            public static class {{name}}Infolist
            {
                public static Schema Configure(Schema schema) => schema.Components({{string.Join(", ", properties.Select(p => $"TextEntry.Make(\"{p.Name}\")"))}});
            }
            """;
        return files;
    });

    static string? Field(IProperty property)
    {
        var type = Nullable.GetUnderlyingType(property.ClrType) ?? property.ClrType;
        var start = type == typeof(bool) ? "Toggle" : type == typeof(DateOnly) ? "DatePicker" : type == typeof(DateTime) || type == typeof(DateTimeOffset) ? "DateTimePicker" : "TextInput";
        if (type != typeof(string) && type != typeof(bool) && type != typeof(DateOnly) && type != typeof(DateTime) && type != typeof(DateTimeOffset)
            && !type.IsPrimitive && type != typeof(decimal) && type != typeof(Guid)) return null;
        var field = $"{start}.Make(\"{property.Name}\")";
        if (!property.IsNullable && type != typeof(bool)) field += ".Required()";
        if (type == typeof(string) && property.GetMaxLength() is { } max) field += $".MaxLength({max})";
        if (type == typeof(decimal) || type != typeof(bool) && type != typeof(char) && type.IsPrimitive) field += ".Numeric()";
        return field;
    }
}
