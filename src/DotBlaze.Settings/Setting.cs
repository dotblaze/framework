using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;

[assembly: DotBlaze.DotBlazePackage]

namespace DotBlaze.Settings;

[Migration("2026_12_21_000001_create_settings")]
public sealed class CreateSettings : Migration
{
    public override void Up() => Schema.Create("app_settings", t =>
    {
        t.Id();
        t.String("scope_key", 96);
        t.String("setting_key", 128);
        t.BigInteger("revision");
        t.Text("payload").Nullable();
        t.Unique("scope_key", "setting_key");
    });
    public override void Down() => Schema.DropIfExists("app_settings");
}

public sealed record SettingValue<T>(T Value, long Revision, bool Overridden);
public sealed class StaleSettingException() : InvalidOperationException("The setting has changed. Reload it before saving.");

/// <summary>One typed key. A reset retains the revision to reject pre-reset edits.</summary>
public sealed class Setting<T>
{
    readonly string scope, key;
    readonly T fallback;
    readonly Func<T, bool> valid;
    public Setting(string key, T fallback, Func<T, bool>? valid = null, string scope = "application")
    {
        if (!Regex.IsMatch(scope, @"\A[a-z0-9._:-]{1,96}\z") || !Regex.IsMatch(key, @"\A[a-z0-9._-]{1,128}\z"))
            throw new ArgumentException("Invalid scope or setting key.");
        this.valid = valid ?? (_ => true);
        if (!this.valid(fallback)) throw new ArgumentException("Invalid default.");
        (this.scope, this.key, this.fallback) = (scope, key, fallback);
    }

    sealed class Row { public string? Payload { get; set; } public long Revision { get; set; } }
    TableQuery Rows() => DB.Table("app_settings").Where("scope_key", scope).Where("setting_key", key);
    string CacheKey => $"settings:{scope}:{key}";

    public Task<SettingValue<T>> Read() => Read(false);
    public Task<SettingValue<T>> Read(bool recoverInvalid) => ReadCore(recoverInvalid, true);
    public Task<SettingValue<T>> ReadFresh() => ReadCore(false, false);

    async Task<SettingValue<T>> ReadCore(bool recoverInvalid, bool useCache)
    {
        var cached = useCache && DB.Connection().Context.Database.CurrentTransaction is null;
        var row = cached ? await Cache.Get<Row>(CacheKey) : null;
        if (row is null)
        {
            row = await Rows().First<Row>();
            if (row is null) return new(fallback, 0, false);
            if (cached) await Cache.Put(CacheKey, row, TimeSpan.FromMinutes(1));
        }
        T value;
        try { value = row.Payload is null ? fallback : JsonSerializer.Deserialize<T>(row.Payload)!; }
        catch (JsonException) when (recoverInvalid) { return new(fallback, row.Revision, false); }
        if (!valid(value))
        {
            if (recoverInvalid) return new(fallback, row.Revision, false);
            throw new InvalidOperationException("Stored value fails validation.");
        }
        return new(value, row.Revision, row.Payload is not null);
    }

    public Task Set(T value, long revision) => valid(value) ? Write(JsonSerializer.Serialize(value), revision)
        : throw new ArgumentException("Invalid setting value.");
    public Task Reset(long revision) => Write(null, revision);

    async Task Write(string? payload, long revision)
    {
        if (revision < 0) throw new ArgumentOutOfRangeException(nameof(revision));
        try
        {
            await DB.Transaction(async () =>
            {
                if (revision == 0)
                {
                    if (await Rows().Exists()) throw new StaleSettingException();
                    await DB.Table("app_settings").Insert(new { scope_key = scope, setting_key = key, revision = 1L, payload });
                }
                else if (await Rows().Where("revision", revision).Update(new { revision = checked(revision + 1), payload }) != 1)
                    throw new StaleSettingException();
                await DB.AfterCommit(() => Cache.Forget(CacheKey));
            });
        }
        catch (System.Data.Common.DbException) when (revision == 0 && DB.Connection().Context.Database.CurrentTransaction is null)
        {
            if (await Rows().Exists()) throw new StaleSettingException();
            throw;
        }
    }
}
