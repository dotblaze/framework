using DotBlaze.Actions;
using DotBlaze.Actions.Imports;
using DotBlaze.Actions.Exports;
using DotBlaze.Forms.Components;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Primitives;

namespace DotBlaze.Panel.Resources;

public abstract partial class Resource<T>
{
    TDefinition Transfer<TDefinition>(Type? type) where TDefinition : class
    {
        if (type is null || type.IsAbstract || !typeof(TDefinition).IsAssignableFrom(type)) throw new InvalidOperationException($"Configure a concrete {typeof(TDefinition).Name} for this action.");
        return (TDefinition)ActivatorUtilities.CreateInstance(Facade.Resolve<IHttpContextAccessor>().HttpContext!.RequestServices, type);
    }
    internal sealed override IReadOnlyList<ImportColumn> ImportColumns(ImportAction action) => Transfer<Importer<T>>(action.ImporterType).GetColumns();
    internal sealed override IReadOnlyList<ExportColumn> ExportColumns(ExportAction action) => Transfer<Exporter<T>>(action.ExporterType).GetColumns();
    internal sealed override async Task<ImportResult> Import(ImportAction action, CsvData csv, IReadOnlyDictionary<string, string> mapping)
    {
        if (!await CanCreate() || !await CanView()) throw new AuthorizationException();
        if (csv.Rows.Count > action.MaximumRows) throw new ArgumentException("Too many import rows.");
        var importer = Transfer<Importer<T>>(action.ImporterType);
        var columns = importer.GetColumns();
        if (columns.Select(c => c.Name).Distinct().Count() != columns.Count) throw new InvalidOperationException("Import column names must be unique.");
        if (mapping.Any(m => !columns.Any(c => c.Name == m.Key) || m.Value.Length > 0 && !csv.Headers.Contains(m.Value))) throw new ArgumentException("Invalid column mapping.");
        if (columns.Any(c => c.IsRequiredMapping && string.IsNullOrEmpty(mapping.GetValueOrDefault(c.Name)))) throw new ArgumentException("Map every required column.");
        if (columns.Any(c => !Fields.Any(f => f.Name == c.Name && !f.IsDisabled && f is not FileUpload))) throw new InvalidOperationException("Import columns must name editable resource form fields; files cannot be imported by storage path.");
        var failures = new List<ImportFailure>();
        var successful = 0;
        for (var i = 0; i < csv.Rows.Count; i++)
        {
            var original = csv.Headers.Select((header, index) => (header, csv.Rows[i][index])).ToDictionary(x => x.header, x => x.Item2);
            var data = columns.Where(c => !string.IsNullOrEmpty(mapping.GetValueOrDefault(c.Name)))
                .ToDictionary(c => c.Name, c => original[mapping[c.Name]]);
            try
            {
                await importer.BeforeValidate(data);
                var invalid = columns.Select(c => c.Validator?.Invoke(data.GetValueOrDefault(c.Name, ""))).Where(e => e is not null).ToArray();
                if (invalid.Length > 0) { failures.Add(new(i + 2, original, string.Join(" ", invalid))); continue; }
                var record = await importer.ResolveRecord(ScopedQuery(), data);
                var form = record is null ? await NewForm() : await Edit(Id(record));
                var values = new Dictionary<string, string>(form.Values);
                foreach (var column in columns) if (data.TryGetValue(column.Name, out var value)) values[column.Name] = value;
                var result = await Save(form.Id, new FormCollection(values.ToDictionary(p => p.Key, p => new StringValues(p.Value))));
                if (result.Errors.Count > 0) failures.Add(new(i + 2, original, string.Join(" ", result.Errors.Values)));
                else successful++;
            }
            catch (Exception e) when (e is AuthorizationException or ModelNotFoundException)
            { failures.Add(new(i + 2, original, "This record is unavailable or you are not allowed to change it.")); }
            catch (Exception e) when (e is FormatException or OverflowException or System.Text.Json.JsonException)
            { failures.Add(new(i + 2, original, "A column contains an invalid value.")); }
            catch (Microsoft.EntityFrameworkCore.DbUpdateException)
            { failures.Add(new(i + 2, original, "The row could not be saved. Check unique values and relationship constraints.")); }
        }
        return new(successful, failures);
    }
    internal sealed override async Task<ExportFile> Export(ExportAction action, IReadOnlyList<string> names, ExportFormat format,
        string search, string sort, bool descending, IReadOnlyDictionary<string, string> filters)
    {
        if (!await CanView()) throw new AuthorizationException();
        var definitions = ExportColumns(action);
        if (names.Count == 0 || names.Distinct().Count() != names.Count || names.Any(n => !definitions.Any(c => c.Name == n))) throw new ArgumentException("Select available export columns.");
        var columns = names.Select(n => definitions.Single(c => c.Name == n)).ToArray();
        var query = Definition.Apply(Search(ScopedQuery(), search), search, sort, descending, filters);
        var records = await query.Take(action.MaximumRows + 1).Get();
        if (records.Count > action.MaximumRows) throw new ArgumentException($"Export at most {action.MaximumRows} records; narrow the table filters.");
        var rows = new List<IReadOnlyList<string>>();
        foreach (var record in records) if (await CanViewRecord(record)) rows.Add(columns.Select(c => c.Value(record)).ToArray());
        var file = TabularFile.Write(Slug, columns.Select(c => c.LabelText).ToArray(), rows, format);
        if (file.Content.Length > 10 * 1024 * 1024) throw new ArgumentException("Export exceeds 10 MB; narrow the table filters.");
        return file;
    }
}
