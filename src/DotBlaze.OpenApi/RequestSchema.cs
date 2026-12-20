using System.Reflection;
using System.Text.Json;
using FluentValidation;
using FluentValidation.Validators;

namespace DotBlaze.OpenApi;

public static class RequestSchema
{
    public static string Infer(Type request, Action<string> warning)
    {
        var rules = (IValidator)Activator.CreateInstance(typeof(RuleSet<>).MakeGenericType(request))!;
        request.GetMethod("Rules")!.Invoke(Activator.CreateInstance(request), [rules]);
        var descriptor = rules.CreateDescriptor();
        var fields = new Dictionary<string, object>();
        var required = new List<string>();
        foreach (var property in request.GetProperties(BindingFlags.Instance | BindingFlags.Public).Where(p => p.CanWrite))
        {
            var name = JsonNamingPolicy.CamelCase.ConvertName(property.Name);
            var type = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
            var schema = new Dictionary<string, object>();
            schema["type"] = Type.GetTypeCode(type) switch
            {
                TypeCode.Int16 or TypeCode.Int32 or TypeCode.Int64 => "integer",
                TypeCode.Boolean => "boolean",
                TypeCode.Decimal or TypeCode.Double or TypeCode.Single => "number",
                TypeCode.DateTime or TypeCode.String => "string",
                _ => "object"
            };
            if (type == typeof(Guid)) { schema["type"] = "string"; schema["format"] = "uuid"; }
            if (type == typeof(DateOnly)) { schema["type"] = "string"; schema["format"] = "date"; }
            if (type == typeof(DateTime)) schema["format"] = "date-time";
            foreach (var (validator, options) in descriptor.GetValidatorsForMember(property.Name))
            {
                if (options.HasCondition || options.HasAsyncCondition) { warning($"Conditional rule on {name}"); continue; }
                switch (validator)
                {
                    case INotNullValidator or INotEmptyValidator:
                        if (!required.Contains(name)) required.Add(name);
                        break;
                    case IEmailValidator:
                        schema["format"] = "email";
                        break;
                    case IBetweenValidator range:
                        schema["minimum"] = range.From;
                        schema["maximum"] = range.To;
                        if (validator.Name == "ExclusiveBetweenValidator")
                            schema["exclusiveMinimum"] = schema["exclusiveMaximum"] = true;
                        break;
                    case IComparisonValidator comparison when comparison.ValueToCompare is int or long or double or decimal:
                        var lower = comparison.Comparison is Comparison.GreaterThan or Comparison.GreaterThanOrEqual;
                        if (!lower && comparison.Comparison is not (Comparison.LessThan or Comparison.LessThanOrEqual))
                        { warning($"Manual comparison needed for {name}"); break; }
                        schema[lower ? "minimum" : "maximum"] = comparison.ValueToCompare;
                        if (comparison.Comparison is Comparison.GreaterThan or Comparison.LessThan)
                            schema[lower ? "exclusiveMinimum" : "exclusiveMaximum"] = true;
                        break;
                    case ILengthValidator length:
                        if (length.Min > 0) schema["minLength"] = length.Min;
                        if (length.Max >= 0) schema["maxLength"] = length.Max;
                        break;
                    default: warning($"Manual schema needed for {name} ({validator.Name})"); break;
                }
            }
            fields.Add(name, schema);
        }
        var result = new Dictionary<string, object> { ["type"] = "object", ["properties"] = fields };
        if (required.Count > 0) result["required"] = required;
        return JsonSerializer.Serialize(result);
    }
}
