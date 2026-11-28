using System.Collections;
using System.ComponentModel.DataAnnotations;
using System.Reflection;

namespace DotBlaze.ArtificialIntelligence;

internal static class StructuredValidation
{
    internal static void Validate(object value)
    {
        var visited = new HashSet<object>(ReferenceEqualityComparer.Instance);
        Visit(value);
        void Visit(object? current)
        {
            if (current is null || !visited.Add(current)) return;
            var type = current.GetType();
            if (type.IsPrimitive || type.IsEnum || current is string or decimal or DateTime or DateTimeOffset or Guid or TimeSpan) return;
            System.ComponentModel.DataAnnotations.Validator.ValidateObject(current, new ValidationContext(current), validateAllProperties: true);
            if (current is IDictionary dictionary)
            {
                foreach (DictionaryEntry entry in dictionary) Visit(entry.Value);
            }
            else if (current is IEnumerable items)
            {
                foreach (var item in items) Visit(item);
            }
            else
            {
                foreach (var property in type.GetProperties(BindingFlags.Instance | BindingFlags.Public))
                    if (property.CanRead && property.GetIndexParameters().Length == 0) Visit(property.GetValue(current));
            }
        }
    }
}
