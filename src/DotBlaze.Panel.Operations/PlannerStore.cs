using DotBlaze.Settings;
using System.Text.Json;

namespace DotBlaze.Panel.Operations;

[Migration("2026_12_26_000001_planner_cards")]
public sealed class PlannerMigration : Migration
{
    public override void Up() => Schema.Create("planner_cards", t =>
    {
        t.Id(); t.String("workspace", 96); t.String("card_key", 32); t.String("lane", 32);
        t.String("parent_key", 32); t.Integer("ordinal"); t.Integer("start_day"); t.Integer("end_day");
        t.String("title", 100); t.Text("payload");
        t.Unique("workspace", "card_key");
        t.Index("workspace", "parent_key", "ordinal");
        t.Index("workspace", "lane", "ordinal");
    });
    public override void Down() => Schema.DropIfExists("planner_cards");
}

public sealed class PlannerStore(string scope)
{
    Setting<bool> Version => new("operations.indexed", false, scope: scope);
    TableQuery Rows() => DB.Table("planner_cards").Where("workspace", scope);
    static async Task<Card[]> Read(TableQuery rows) =>
        (await rows.OrderBy("ordinal").Pluck("payload")).Select(p => JsonSerializer.Deserialize<Card>((string)p!)!).ToArray();
    public Task<Card[]> All() => Read(Rows());
    public Task<Card[]> Branch(string? parent) => Read(Rows().Where("parent_key", parent ?? "root"));
    public Task<Card[]> Lane(string lane, int offset, int size) =>
        Read(Rows().Where("lane", lane).Offset(offset).Limit(size));
    public Task<Card[]> Period(DateOnly from, DateOnly to) =>
        Read(Rows().Where("start_day", "<=", to.DayNumber).Where("end_day", ">=", from.DayNumber));
    public async Task<Card[]> Search(string text)
    {
        var found = (await Read(Rows().Where("title", "like", "%" + text + "%").Limit(100))).ToDictionary(c => c.Id);
        for (int level = 0; level < 6; level++)
        {
            var parents = found.Values.Select(c => c.Parent).OfType<string>().Except(found.Keys).ToArray();
            if (parents.Length == 0) break;
            foreach (var parent in await Read(Rows().WhereIn("card_key", parents))) found[parent.Id] = parent;
        }
        return found.Values.ToArray();
    }
    public async Task<long> Revision()
    {
        var version = await Version.Read();
        if (version.Value) return version.Revision;
        var legacy = await new Setting<Card[]>("operations.cards", [], scope: scope).Read();
        if (legacy.Value.Length == 0) return 0;
        try { await Save(legacy.Value, 0); }
        catch (StaleSettingException) { }
        return (await Version.Read()).Revision;
    }
    public Task Save(Card[] cards, long revision) => DB.Transaction(async () =>
    {
        await Version.Set(true, revision);
        var old = await All();
        var existing = old.Select((card, index) => (card, index)).ToDictionary(x => x.card.Id);
        for (int i = 0; i < cards.Length; i++)
        {
            var c = cards[i];
            var values = new { workspace = scope, card_key = c.Id, lane = c.Lane, parent_key = c.Parent ?? "root",
                ordinal = i, start_day = c.Start.DayNumber, end_day = c.End.DayNumber, title = c.Name, payload = JsonSerializer.Serialize(c) };
            if (!existing.TryGetValue(c.Id, out var previous)) await DB.Table("planner_cards").Insert(values);
            else if (previous != (c, i)) await Rows().Where("card_key", c.Id).Update(values);
        }
    });
}

public sealed record BoardItem(string Id, string Title, string Lane, long Revision);
public interface IResourceBoard
{
    IReadOnlyList<string> Lanes { get; }
    Task<BoardItem[]> Page(string lane, int offset, int size);
    Task Move(string id, long revision, string lane, int position);
}

// The host supplies a tenant-scoped query and a conditional write, including any workflow transition.
public sealed class ResourceBoard<T>(IReadOnlyList<string> lanes,
    Func<string, int, int, Task<IEnumerable<T>>> query, Func<T, BoardItem> project,
    Func<string, Task<T>> resolve, Func<T, string, Task<bool>> allowed,
    Func<T, long, string, int, Task<bool>> update) : IResourceBoard
{
    public IReadOnlyList<string> Lanes => lanes;
    public async Task<BoardItem[]> Page(string lane, int offset, int size)
    {
        if (!lanes.Contains(lane) || offset < 0 || size is < 1 or > 101) throw new ArgumentException();
        return (await query(lane, offset, size)).Take(size).Select(project).Where(c => c.Lane == lane).ToArray();
    }
    public Task Move(string id, long revision, string lane, int position) => DB.Transaction(async () =>
    {
        var record = await resolve(id);
        if (project(record).Id != id || !lanes.Contains(lane) || position < 0 || !await allowed(record, lane)) throw new AuthorizationException();
        if (project(record).Revision != revision || !await update(record, revision, lane, position))
            throw new StaleSettingException();
    });
}
