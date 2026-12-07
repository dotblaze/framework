using System.Text.Json;
using DotBlaze.Forms.Components;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Primitives;
using PanelAction = DotBlaze.Actions.Action;

namespace DotBlaze.Panel.Live;

// Table interaction: search, sorting, pagination.
public sealed partial class ResourcePageComponent
{
    public void ApplySearch() { PageNumber = 1; SelectedRecords.Clear(); }
    public void SortBy(string column) { Descending = Sort == column && !Descending; Sort = column; PageNumber = 1; SelectedRecords.Clear(); }
    public void GoToPage(int page) { PageNumber = page; SelectedRecords.Clear(); }
}
