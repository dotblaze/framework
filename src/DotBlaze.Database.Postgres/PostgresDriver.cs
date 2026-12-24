using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.Configuration;
using Npgsql;
using Microsoft.EntityFrameworkCore.Query.SqlExpressions;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;
using Npgsql.EntityFrameworkCore.PostgreSQL.Query.Expressions.Internal;
using Npgsql.Internal;
using Npgsql.Internal.Postgres;

#pragma warning disable EF1001, NPG9001   // PgUnknownBinaryExpression and Npgsql's converter API are public but marked internal/experimental

namespace DotBlaze.Drivers;

/// <summary>PostgreSQL driver ("pgsql") on Npgsql.</summary>
public sealed class PostgresDriver : IDatabaseDriver
{
    public void Configure(DbContextOptionsBuilder options, IConfigurationSection connection, string contentRoot)
    {
        var cs = connection["connection_string"] ?? new NpgsqlConnectionStringBuilder
        {
            Host = connection["host"] ?? "127.0.0.1",
            Port = int.Parse(connection["port"] ?? "5432"),
            Database = connection["database"],
            Username = connection["username"],
            Password = connection["password"],
        }.ConnectionString;
        // vector columns read as float[] (pgvector); float[] parameters stay real[] and are cast to vector on assignment.
        options.UseNpgsql(cs, npgsql => npgsql.ConfigureDataSource(source => source.AddTypeInfoResolverFactory(new VectorTypeInfoResolverFactory())));
    }

    public bool SupportsVectors => true;

    static readonly RelationalTypeMapping DoubleMapping = new DoubleTypeMapping("double precision", System.Data.DbType.Double);
    static readonly RelationalTypeMapping VectorMapping = new StringTypeMapping("vector", System.Data.DbType.String);

    /// <summary><c>VectorSql.CosineDistance(m.Embedding, vector)</c> becomes <c>embedding &lt;=&gt; @p::vector</c>.</summary>
    public void ConfigureModel(ModelBuilder builder) =>
        builder.HasDbFunction(typeof(VectorSql).GetMethod(nameof(VectorSql.CosineDistance))!)
            .HasTranslation(args => new PgUnknownBinaryExpression(args[0],
                new SqlUnaryExpression(System.Linq.Expressions.ExpressionType.Convert, args[1], typeof(float[]), VectorMapping),
                "<=>", typeof(double), DoubleMapping));

    public void Identity(AddColumnOperation column) =>
        column.AddAnnotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn);

    public IEnumerable<string> ChangeColumn(ColumnChange c)
    {
        var column = $"ALTER COLUMN {c.Quote(c.Column)}";
        // The old default may not convert to the new type. Identity columns have no default to drop.
        var actions = new List<string>();
        if (!c.AutoIncrement) actions.Add($"{column} DROP DEFAULT");
        // An explicit cast allows text to number, boolean, or date. Strings need none, and an explicit one would silently cut off
        // values longer than the new length instead of failing.
        actions.Add($"{column} TYPE {c.Type}" + (c.ClrType == typeof(string) ? "" : $" USING {c.Quote(c.Column)}::{c.Type}"));
        actions.Add($"{column} {(c.Nullable ? "DROP" : "SET")} NOT NULL");
        if (c.Default is not null && !c.AutoIncrement) actions.Add($"{column} SET DEFAULT {c.Default}");
        yield return $"ALTER TABLE {c.Quote(c.Table)} {string.Join(", ", actions)}";
    }

    public async Task DropAllTables(DbConnection connection)
    {
        var tables = new List<string>();
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = "SELECT tablename FROM pg_tables WHERE schemaname = current_schema()";
            await using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync()) tables.Add(reader.GetString(0));
        }
        if (tables.Count == 0) return;

        await using var drop = connection.CreateCommand();
        drop.CommandText = $"DROP TABLE IF EXISTS {string.Join(", ", tables.Select(t => $"\"{t.Replace("\"", "\"\"")}\""))} CASCADE";
        await drop.ExecuteNonQueryAsync();
    }
}

/// <summary>Reads and writes pgvector's binary format (dimensions, unused, then float4 values) as <c>float[]</c>.</summary>
sealed class VectorConverter : PgStreamingConverter<float[]>
{
    public override float[] Read(PgReader reader) => Read(async: false, reader, CancellationToken.None).GetAwaiter().GetResult();
    public override ValueTask<float[]> ReadAsync(PgReader reader, CancellationToken cancellationToken = default) => Read(async: true, reader, cancellationToken);

    static async ValueTask<float[]> Read(bool async, PgReader reader, CancellationToken cancellationToken)
    {
        await Buffer(async, reader, 2 * sizeof(ushort), cancellationToken);
        var vector = new float[reader.ReadUInt16()];
        reader.ReadUInt16();
        for (var i = 0; i < vector.Length; i++)
        {
            await Buffer(async, reader, sizeof(float), cancellationToken);
            vector[i] = reader.ReadFloat();
        }
        return vector;
    }

    static async ValueTask Buffer(bool async, PgReader reader, int count, CancellationToken cancellationToken)
    {
        if (!reader.ShouldBuffer(count)) return;
        if (async) await reader.BufferAsync(count, cancellationToken);
        else reader.Buffer(count);
    }

    public override Size GetSize(SizeContext context, float[] value, ref object? writeState) => 2 * sizeof(ushort) + sizeof(float) * value.Length;

    public override void Write(PgWriter writer, float[] value) => Write(async: false, writer, value, CancellationToken.None).GetAwaiter().GetResult();
    public override ValueTask WriteAsync(PgWriter writer, float[] value, CancellationToken cancellationToken = default) => Write(async: true, writer, value, cancellationToken);

    static async ValueTask Write(bool async, PgWriter writer, float[] value, CancellationToken cancellationToken)
    {
        await Flush(async, writer, 2 * sizeof(ushort), cancellationToken);
        writer.WriteUInt16(checked((ushort)value.Length));
        writer.WriteUInt16(0);
        foreach (var v in value)
        {
            await Flush(async, writer, sizeof(float), cancellationToken);
            writer.WriteFloat(v);
        }
    }

    static async ValueTask Flush(bool async, PgWriter writer, int count, CancellationToken cancellationToken)
    {
        if (!writer.ShouldFlush(count)) return;
        if (async) await writer.FlushAsync(cancellationToken);
        else writer.Flush();
    }
}

/// <summary>Maps the <c>vector</c> type to <c>float[]</c> only for vector fields, so other float[] parameters remain real[].</summary>
sealed class VectorTypeInfoResolverFactory : PgTypeInfoResolverFactory
{
    public override IPgTypeInfoResolver CreateResolver() => new Resolver();
    public override IPgTypeInfoResolver? CreateArrayResolver() => null;

    sealed class Resolver : IPgTypeInfoResolver
    {
        readonly TypeInfoMappingCollection mappings = new();

        public Resolver() => mappings.AddType<float[]>("vector",
            static (options, mapping, _) => mapping.CreateInfo(options, new VectorConverter()),
            mapping => mapping with { MatchRequirement = MatchRequirement.DataTypeName });

        public PgTypeInfo? GetTypeInfo(Type? type, DataTypeName? dataTypeName, PgSerializerOptions options) => mappings.Find(type, dataTypeName, options);
    }
}
