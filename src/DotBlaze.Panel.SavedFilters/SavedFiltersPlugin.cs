using System.Security.Cryptography;
using System.Text.Json;
using DotBlaze.Panel.Contracts;
using DotBlaze.Settings;

[assembly: DotBlaze.DotBlazePackage]

namespace DotBlaze.Panel.SavedFilters;

public sealed class SavedFiltersPlugin : ISavedFilters
{
    public string GetId() => "saved-filters";
    public void Register(Panel panel) { }

    static Setting<SavedFilterSet> Store(FilterOwner owner) => new(
        "panel.views." + Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(owner))), new(new()));

    public async Task<(SavedFilterSet, long)> Read(FilterOwner owner)
    {
        var state = await Store(owner).Read();
        return (state.Value, state.Revision);
    }

    public async Task<bool> Save(FilterOwner owner, SavedFilterSet set, long revision)
    {
        try { await Store(owner).Set(set, revision); return true; }
        catch (StaleSettingException) { return false; }
    }
}
