using DotBlaze.MediaLibrary;
using DotBlaze.Workflow;

[assembly: DotBlaze.DotBlazePackage]
namespace DotBlaze.Document;

[Migration("2026_12_22_000003_documents")]
public sealed class DocumentMigration : Migration
{
    public override void Up() => Schema.Create("document_versions", t =>
    {
        t.Id(); t.String("tenant", 96); t.String("document_key", 96); t.String("owner_key", 192); t.String("subject").Unique();
        t.BigInteger("media_id"); t.BigInteger("amount"); t.String("category"); t.Integer("published");
    });
    public override void Down() => Schema.DropIfExists("document_versions");
}

public sealed class Revision
{
    public long Id { get; set; }
    public string OwnerKey { get; set; } = "";
    public string DocumentKey { get; set; } = "";
    public string Subject { get; set; } = "";
    public string Category { get; set; } = "";
    public long MediaId { get; set; }
    public long Amount { get; set; }
    public int Published { get; set; }
    public long RevisionNumber { get; set; }
    public string Stage { get; set; } = "";
    public string Applicant { get; set; } = "";
}

/// <summary>Construct for a server-resolved workspace member. Each submission owns an immutable file.</summary>
public sealed class Documents(string tenant, string actor, Func<Task<bool>> reviewer, IFilesystem disk, Func<WorkItem, Task>? notify = null,
    Func<WorkItem, Task>? onDecision = null)
{
    TableQuery Rows() => DB.Table("document_versions").Where("tenant", tenant);
    Library Media => new(tenant, disk, async subject => await Visible(subject));
    Workflow.Process Flow => new(tenant, [
        new("draft", "submit", "review", (item, user) => Task.FromResult(item.Applicant == user)),
        new("review", "approve", "approved", Review),
        new("review", "return", "returned", Review),
        new("review", "reject", "rejected", Review)
    ], notify);
    async Task<bool> Review(WorkItem item, string user) => item.Applicant != user && await reviewer();
    async Task<bool> Visible(string subject) => (await Flow.Find(subject)) is { } item && (item.Applicant == actor || await reviewer());

    public async Task<string> Submit(string key, string category, long amount, Stream attachment)
    {
        if (string.IsNullOrWhiteSpace(key) || key.Length > 96 || string.IsNullOrWhiteSpace(category) || category.Length > 80 || amount < 0)
            throw new ArgumentException("Invalid document.");
        var subject = Guid.NewGuid().ToString("N");
        await DB.Transaction(async () =>
        {
            await Flow.Start(subject, actor);
            var media = await Media.Attach(subject, "document", "attachment.bin", attachment);
            await DB.Table("document_versions").Insert(new { tenant, document_key = key, owner_key = actor, subject, category, amount, media_id = media, published = 0 });
            await Flow.Move(subject, 1, actor, "submit", "Submitted for review");
        });
        return subject;
    }

    async Task<TableQuery> VisibleRows(string? stage = null)
    {
        var query = DB.Table("document_versions").Join("workflow_items", "document_versions.subject", "=", "workflow_items.subject")
            .Where("document_versions.tenant", tenant).Where("workflow_items.tenant", tenant)
            .Select("document_versions.id", "document_versions.subject", "document_key", "owner_key", "category", "amount", "published",
                "media_id", "stage", "revision as revision_number", "applicant");
        if (!await reviewer()) query.Where("applicant", actor);
        if (stage != null) query.Where("stage", stage);
        return query.OrderByDesc("document_versions.id");
    }

    public async Task<List<Revision>> List(string? stage = null) => await (await VisibleRows(stage)).Get<Revision>();

    public async Task<List<Revision>> Page(int offset, int size)
    {
        if (offset < 0 || size is < 1 or > 101) throw new ArgumentOutOfRangeException();
        return await (await VisibleRows()).Offset(offset).Limit(size).Get<Revision>();
    }

    public async Task<Revision?> Previous(string subject)
    {
        var current = await (await VisibleRows()).Where("document_versions.subject", subject).First<Revision>()
            ?? throw new AuthorizationException();
        return await (await VisibleRows()).Where("owner_key", current.OwnerKey).Where("document_key", current.DocumentKey)
            .Where("document_versions.id", "<", current.Id).First<Revision>();
    }

    public async Task<List<Revision>> ReportRows(string source, string group, string? filter) =>
        await (await ReportQuery(source, group, filter)).Limit(10001).Get<Revision>();

    public async IAsyncEnumerable<List<Revision>> ReportPages(string source, string group, string? filter,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken token = default)
    {
        long? before = null;
        while (true)
        {
            token.ThrowIfCancellationRequested();
            var query = await ReportQuery(source, group, filter);
            if (before.HasValue) query.Where("document_versions.id", "<", before.Value);
            var rows = await query.Limit(500).Get<Revision>();
            if (rows.Count > 0) yield return rows;
            if (rows.Count < 500) yield break;
            before = rows[^1].Id;
        }
    }

    async Task<TableQuery> ReportQuery(string source, string group, string? filter)
    {
        var query = await VisibleRows(source == "review" ? "review" : null);
        if (source == "published") query.Where("published", 1);
        else if (source is not ("review" or "history")) throw new ArgumentException("Invalid source.");
        var field = group switch
        {
            "document" => "document_key", "category" => "category", "stage" => "stage",
            _ => throw new ArgumentException("Unknown group.")
        };
        if (!string.IsNullOrEmpty(filter)) query.Where(field, filter);
        return query;
    }

    public Task Decide(string subject, long version, string action, string reason) => DB.Transaction(async () =>
    {
        var row = await Rows().Where("subject", subject).First<Revision>() ?? throw new AuthorizationException();
        if (action is not ("approve" or "return" or "reject")) throw new AuthorizationException();
        await Flow.Move(subject, version, actor, action, reason);
        if (onDecision != null) await onDecision((await Flow.Find(subject))!);
        if (action != "approve") return;
        await Rows().Where("document_key", row.DocumentKey).Where("owner_key", row.OwnerKey).Update(new { published = 0 });
        await Rows().Where("subject", subject).Update(new { published = 1 });
    });

    public async Task<Stream> Download(string subject)
    {
        var row = await Rows().Where("subject", subject).First<Revision>() ?? throw new AuthorizationException();
        return await Media.Open(row.MediaId);
    }

    public async Task<string> Restore(string subject)
    {
        var row = await Rows().Where("subject", subject).Where("owner_key", actor).First<Revision>()
            ?? throw new AuthorizationException();
        await using var file = await Download(subject);
        return await Submit(row.DocumentKey, row.Category, row.Amount, file);
    }
}
