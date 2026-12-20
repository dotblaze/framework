namespace DotBlaze.Panel
{
    public sealed record SearchHit(string Resource, string Title, string Url);

    public partial class PanelOptions
    {
        public bool HasGlobalSearch { get; internal set; }
    }

    public sealed partial class Panel
    {
        public Panel GlobalSearch(bool enabled = true) { HasGlobalSearch = enabled; return this; }
    }

    public abstract partial class Resource
    {
        internal virtual Task<List<SearchHit>> Matches(PanelOptions panel, string term) => Task.FromResult(new List<SearchHit>());
    }

    public sealed partial class PanelRuntime
    {
        internal async Task<List<SearchHit>> SearchAll(string panelId, string term)
        {
            var options = Options(panelId);
            if (!options.HasGlobalSearch) throw new AuthorizationException();
            var resources = await Navigation(options);
            List<SearchHit> results = [];
            foreach (var resource in resources)
            {
                results.AddRange(await resource.Matches(options, term));
                if (results.Count >= 20) break;
            }
            return results.Take(20).ToList();
        }
    }
}

namespace DotBlaze.Panel.Resources
{
    public abstract partial class Resource<T>
    {
        /// <summary>Opt in with a database predicate applied to the resource's scoped query.</summary>
        protected virtual System.Linq.Expressions.Expression<Func<T, bool>>? GlobalSearch(string term) => null;
        protected virtual string GlobalSearchTitle(T record) => Id(record);

        internal sealed override async Task<List<SearchHit>> Matches(PanelOptions panel, string term)
        {
            var operations = panel.Routes.Values.Where(r => r.ResourceType == GetType()).Select(r => r.Operation).ToArray();
            var view = operations.Contains("view");
            if (!view && !operations.Contains("edit")) return [];
            var predicate = GlobalSearch(term);
            if (predicate is null) return [];
            var query = ScopedQuery().Where(predicate);
            List<SearchHit> hits = [];
            foreach (var record in await query.Take(25).Get())
            {
                if (!await CanViewRecord(record) || !view && !await CanEdit(record)) continue;
                hits.Add(new(Label, GlobalSearchTitle(record), panel.ResourceUrl(this, view ? "view" : "edit", Id(record))));
                if (hits.Count == 5) break;
            }
            return hits;
        }
    }
}
