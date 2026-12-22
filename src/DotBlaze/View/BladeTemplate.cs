using System.Collections;
using System.Collections.Concurrent;
using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Text.Unicode;
using Microsoft.AspNetCore.Html;

namespace DotBlaze;

/// <summary>A syntax or rendering error in a <see cref="BladeTemplate"/>, with its 1-based line and column.</summary>
public sealed class BladeTemplateException(string message, int line, int column) : Exception($"{message} (line {line})")
{
    public int Line { get; } = line;
    public int Column { get; } = column;
    /// <summary>The message without the line number.</summary>
    public string Reason { get; } = message;
}

/// <summary>
/// A Blade template from a string (an email template stored in the database, for example), rendered at runtime in a
/// sandbox. Templates support echoes, <c>@if</c>, <c>@foreach</c>, and filters over the data you pass, but cannot call
/// methods or reach anything else, so it is safe to let users edit them.
/// <code>
/// var html = BladeTemplate.Compile(template.Body).Render(new { user, order });
/// </code>
/// </summary>
public sealed class BladeTemplate
{
    const int CacheLimit = 500;
    // Parsing, evaluating, and writing recurse: these keep the deepest template far from the end of a thread's stack.
    const int NestingLimit = 100, DepthLimit = 500;
    static readonly ConcurrentDictionary<string, BladeTemplate> Cache = new();
    static readonly ConcurrentDictionary<string, Func<object?, object?[], object?>> CustomFilters = new(StringComparer.OrdinalIgnoreCase);
    static readonly HtmlEncoder Encoder = HtmlEncoder.Create(UnicodeRanges.All);

    readonly List<Node> nodes;

    BladeTemplate(string source, List<Node> nodes)
    {
        Source = source;
        this.nodes = nodes;
    }

    public string Source { get; }

    /// <summary>The most characters one rendering may produce, including text it only builds along the way. Default 20 million.</summary>
    public static long MaxCharacters { get; set; } = 20_000_000;

    /// <summary>The most steps (nodes, loop items, and parts of expressions) one rendering may take. Default 5 million.</summary>
    public static long MaxOperations { get; set; } = 5_000_000;

    /// <summary>
    /// Parse a template, or take it from the cache. Throws <see cref="BladeTemplateException"/> for a syntax error, so
    /// it also validates a template before you save it.
    /// </summary>
    public static BladeTemplate Compile(string source)
    {
        if (Cache.TryGetValue(source, out var cached)) return cached;
        var template = new BladeTemplate(source, new Parser(source).Parse());
        if (Cache.Count >= CacheLimit) Cache.Clear();
        Cache[source] = template;
        return template;
    }

    /// <summary>Render as HTML: <c>{{ }}</c> output is HTML-encoded.</summary>
    public string Render(object? data = null) => Run(data, html: true);

    /// <summary>Render as plain text (an email subject, a text body): nothing is encoded.</summary>
    public string RenderText(object? data = null) => Run(data, html: false);

    /// <summary>
    /// Add a filter for every template: <c>BladeTemplate.Filter("money", (value, args) => ...)</c>, then
    /// <c>{{ order.Total | money }}</c>. Return an <see cref="IHtmlContent"/> to output HTML without encoding.
    /// </summary>
    public static void Filter(string name, Func<object?, object?[], object?> filter) => CustomFilters[name] = filter;

    string Run(object? data, bool html)
    {
        var context = new Context(this, data, html);
        Write(nodes, context);
        return context.Output.ToString();
    }

    // ---------- rendering ----------

    enum Flow { Normal, Break, Continue }

    sealed class Context(BladeTemplate template, object? data, bool html)
    {
        public readonly StringBuilder Output = new();
        public readonly object? Data = data;
        public readonly bool Html = html;
        public readonly List<(string Name, object? Value)> Locals = [];
        public readonly Stack<BladeLoop> Loops = new();
        long characters, operations;
        public BladeTemplateException Error(string message, int at) => template.ErrorAt(message, at);

        public void Count(int at)
        {
            if (++operations > MaxOperations) throw Error("The template takes too long to render.", at);
        }

        public void Produce(long length, int at)
        {
            if ((characters += length) > MaxCharacters) throw Error("The template produces too much text.", at);
        }
    }

    static Flow Write(List<Node> list, Context c)
    {
        foreach (var node in list)
        {
            c.Count(0);
            switch (node)
            {
                case TextNode t:
                    c.Produce(t.Text.Length, 0);
                    c.Output.Append(t.Text);
                    break;
                case EchoNode e:
                    WriteValue(e.Value.Eval(c), e.Raw, e.Value.At, c);
                    break;
                case IfNode i:
                    foreach (var (condition, body) in i.Branches)
                    {
                        if (condition != null && !Truthy(condition.Eval(c))) continue;
                        var flow = Write(body, c);
                        if (flow != Flow.Normal) return flow;
                        break;
                    }
                    break;
                case ForeachNode f:
                    {
                        var items = f.Items.Eval(c);
                        if (items is string || (items != null && Unwrap(items) is not IEnumerable))
                            throw c.Error($"@foreach needs a list, but got {Describe(items)}.", f.Items.At);
                        var list2 = items == null ? [] : ((IEnumerable)Unwrap(items)!).Cast<object?>().ToList();
                        if (list2.Count == 0)
                        {
                            if (f.Empty != null && Write(f.Empty, c) is var flow && flow != Flow.Normal) return flow;
                            break;
                        }

                        var loop = new BladeLoop(list2.Count, c.Loops.Count > 0 ? c.Loops.Peek() : null);
                        c.Loops.Push(loop);
                        c.Locals.Add((f.Variable, null));
                        try
                        {
                            foreach (var item in list2)
                            {
                                c.Count(f.Items.At);
                                loop.Advance();
                                c.Locals[^1] = (f.Variable, item);
                                if (Write(f.Body, c) == Flow.Break) break;
                            }
                        }
                        finally
                        {
                            c.Locals.RemoveAt(c.Locals.Count - 1);
                            c.Loops.Pop();
                        }
                        break;
                    }
                case JumpNode j:
                    if (j.Condition == null || Truthy(j.Condition.Eval(c))) return j.Continue ? Flow.Continue : Flow.Break;
                    break;
            }
        }
        return Flow.Normal;
    }

    static void WriteValue(object? value, bool raw, int at, Context c)
    {
        value = Unwrap(value);
        if (value is IHtmlContent content)
        {
            using var writer = new StringWriter();
            content.WriteTo(writer, Encoder);
            c.Produce(writer.GetStringBuilder().Length, at);
            c.Output.Append(writer);
            return;
        }
        var text = Format(value);
        c.Produce(text.Length, at);
        c.Output.Append(raw || !c.Html ? text : Encoder.Encode(text));
    }

    static string Format(object? value) => Unwrap(value) switch
    {
        null => "",
        bool b => b ? "true" : "false",
        IFormattable f => f.ToString(null, CultureInfo.CurrentCulture),
        var v => v.ToString() ?? "",
    };

    BladeTemplateException ErrorAt(string message, int at) => Parser.Error(Source, message, at);

    // ---------- values ----------

    /// <summary>JSON values become plain .NET values.</summary>
    static object? Unwrap(object? value) => value is JsonElement json
        ? json.ValueKind switch
        {
            JsonValueKind.String => json.GetString(),
            JsonValueKind.Number => json.TryGetInt64(out var l) ? l : json.GetDecimal(),
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.Null or JsonValueKind.Undefined => null,
            JsonValueKind.Array => json.EnumerateArray().Select(e => (object?)e).ToList(),
            _ => json,
        }
        : value;

    static bool Truthy(object? value) => Unwrap(value) switch
    {
        null => false,
        bool b => b,
        string s => s.Length > 0,
        ICollection collection => collection.Count > 0,
        IEnumerable e => e.GetEnumerator().MoveNext(),
        var v when IsNumber(v) => Convert.ToDouble(v, CultureInfo.InvariantCulture) != 0,
        _ => true,
    };

    static bool IsNumber(object? v) => v is sbyte or byte or short or ushort or int or uint or long or ulong or float or double or decimal;

    static string Describe(object? value) => Unwrap(value) switch
    {
        null => "null",
        string => "text",
        var v => v.GetType().Name,
    };

    // Types a template must never reach, even through a property.
    static bool Forbidden(object? value) =>
        value is Type or MemberInfo or Assembly or Module or Delegate or IServiceProvider or Stream or System.Threading.Tasks.Task;

    static readonly ConcurrentDictionary<(Type, string), PropertyInfo?> Properties = new();

    static object? Member(object? target, string name, int at, Context c)
    {
        var value = MemberValue(target, name, at, c);
        if (Forbidden(value)) throw c.Error($"\"{name}\" cannot be used in a template.", at);
        return value;
    }

    static object? MemberValue(object? target, string name, int at, Context c)
    {
        target = Unwrap(target);
        if (target == null) return null;
        switch (target)
        {
            case JsonElement { ValueKind: JsonValueKind.Object } json:
                foreach (var p in json.EnumerateObject())
                    if (string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)) return p.Value;
                throw c.Error($"Unknown property \"{name}\".", at);
            case IDictionary<string, object?> dictionary:
                if (TryKey(dictionary.Keys, name, out var key)) return dictionary[key];
                throw c.Error($"Unknown key \"{name}\".", at);
            case IDictionary dictionary:
                foreach (var k in dictionary.Keys)
                    if (k is string s && string.Equals(s, name, StringComparison.OrdinalIgnoreCase)) return dictionary[k];
                throw c.Error($"Unknown key \"{name}\".", at);
        }

        var property = Properties.GetOrAdd((target.GetType(), name), static k =>
            k.Item1.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Where(p => p.GetIndexParameters().Length == 0 && p.GetMethod?.IsPublic == true && p.GetCustomAttribute<HiddenAttribute>() == null)
                .OrderBy(p => p.Name == k.Item2 ? 0 : 1)
                .FirstOrDefault(p => string.Equals(p.Name, k.Item2, StringComparison.OrdinalIgnoreCase)));
        if (property == null) throw c.Error($"{target.GetType().Name} has no property \"{name}\".", at);

        return property.GetValue(target);
    }

    static bool TryKey(IEnumerable<string> keys, string name, out string key)
    {
        foreach (var k in keys)
            if (k == name || string.Equals(k, name, StringComparison.OrdinalIgnoreCase)) { key = k; return true; }
        key = "";
        return false;
    }

    static object? Index(object? target, object? index, int at, Context c)
    {
        target = Unwrap(target);
        index = Unwrap(index);
        if (target == null || index == null) return null;
        if (index is string name && target is not string && target is not IList) return Member(target, name, at, c);
        if (!IsNumber(index)) throw c.Error($"Cannot index {Describe(target)} with {Describe(index)}.", at);

        var i = Convert.ToInt32(index, CultureInfo.InvariantCulture);
        var result = target switch
        {
            string s => i >= 0 && i < s.Length ? s[i].ToString() : null,
            IList list => i >= 0 && i < list.Count ? list[i] : null,
            IEnumerable e => e.Cast<object?>().ElementAtOrDefault(i),
            _ => throw c.Error($"Cannot index {Describe(target)}.", at),
        };
        if (Forbidden(result)) throw c.Error("This value cannot be used in a template.", at);
        return result;
    }

    static object? Variable(string name, int at, Context c)
    {
        for (var i = c.Locals.Count - 1; i >= 0; i--)
            if (string.Equals(c.Locals[i].Name, name, StringComparison.Ordinal)) return c.Locals[i].Value;
        if (name is "Loop" or "loop")
            return c.Loops.Count > 0 ? c.Loops.Peek() : throw c.Error("Loop is only available inside @foreach.", at);
        if (c.Data == null) throw c.Error($"Unknown variable \"{name}\".", at);
        try
        {
            return Member(c.Data, name, at, c);
        }
        catch (BladeTemplateException)
        {
            throw c.Error($"Unknown variable \"{name}\".", at);
        }
    }

    static bool Equal(object? a, object? b)
    {
        a = Unwrap(a);
        b = Unwrap(b);
        if (a == null || b == null) return a == null && b == null;
        if (IsNumber(a) && IsNumber(b)) return Compare(a, b) == 0;
        if (a is Enum && b is string) return string.Equals(a.ToString(), (string)b, StringComparison.OrdinalIgnoreCase);
        if (b is Enum && a is string) return string.Equals(b.ToString(), (string)a, StringComparison.OrdinalIgnoreCase);
        if (a is Enum && IsNumber(b)) return Convert.ToInt64(a, CultureInfo.InvariantCulture) == Convert.ToInt64(b, CultureInfo.InvariantCulture);
        return a.Equals(b);
    }

    static int Compare(object a, object b)
    {
        if (IsNumber(a) && IsNumber(b))
            return a is double or float || b is double or float
                ? Convert.ToDouble(a, CultureInfo.InvariantCulture).CompareTo(Convert.ToDouble(b, CultureInfo.InvariantCulture))
                : Convert.ToDecimal(a, CultureInfo.InvariantCulture).CompareTo(Convert.ToDecimal(b, CultureInfo.InvariantCulture));
        if (a is string sa && b is string sb) return string.CompareOrdinal(sa, sb);
        if (a.GetType() == b.GetType() && a is IComparable comparable) return comparable.CompareTo(b);
        throw new InvalidOperationException($"Cannot compare {Describe(a)} with {Describe(b)}.");
    }

    static object? Arithmetic(string op, object? a, object? b, int at, Context c)
    {
        a = Unwrap(a);
        b = Unwrap(b);
        if (op == "+" && (a is string || b is string))
        {
            string left = Format(a), right = Format(b);
            c.Produce(left.Length + (long)right.Length, at);
            return left + right;
        }
        if (a == null || b == null) return null;
        if (!IsNumber(a) || !IsNumber(b)) throw c.Error($"Cannot use {op} on {Describe(a)} and {Describe(b)}.", at);
        if (a is double or float || b is double or float)
        {
            double x = Convert.ToDouble(a, CultureInfo.InvariantCulture), y = Convert.ToDouble(b, CultureInfo.InvariantCulture);
            return op switch { "+" => x + y, "-" => x - y, "*" => x * y, "/" => x / y, _ => x % y };
        }
        decimal m = Convert.ToDecimal(a, CultureInfo.InvariantCulture), n = Convert.ToDecimal(b, CultureInfo.InvariantCulture);
        if (op is "/" or "%" && n == 0) throw c.Error("Division by zero.", at);
        var result = op switch { "+" => m + n, "-" => m - n, "*" => m * n, "/" => m / n, _ => m % n };
        // Integers stay integers (except for division), like C#.
        return op != "/" && a is not decimal && b is not decimal && result == decimal.Truncate(result) && result is >= long.MinValue and <= long.MaxValue
            ? (long)result : result;
    }

    static object? ApplyFilter(string name, object? value, object?[] args, int at, Context c)
    {
        var result = Filtered(name, value, args, at, c);
        if (result is string text) c.Produce(text.Length, at);
        return result;
    }

    static object? Filtered(string name, object? value, object?[] args, int at, Context c)
    {
        value = Unwrap(value);
        string Arg(int i, string fallback) => args.Length > i && args[i] != null ? Format(args[i]) : fallback;
        int IntArg(int i, int fallback) => args.Length > i && IsNumber(Unwrap(args[i])) ? Convert.ToInt32(Unwrap(args[i]), CultureInfo.InvariantCulture) : fallback;

        switch (name.ToLowerInvariant())
        {
            case "upper": return Format(value).ToUpper(CultureInfo.CurrentCulture);
            case "lower": return Format(value).ToLower(CultureInfo.CurrentCulture);
            case "title": return CultureInfo.CurrentCulture.TextInfo.ToTitleCase(Format(value).ToLower(CultureInfo.CurrentCulture));
            case "trim": return Format(value).Trim();
            case "limit": return Str.Limit(Format(value), IntArg(0, 100), Arg(1, "..."));
            case "default": return value == null || (value is string s && s.Length == 0) ? (args.Length > 0 ? args[0] : "") : value;
            case "count":
                return value switch
                {
                    null => 0,
                    string str => str.Length,
                    ICollection collection => collection.Count,
                    IEnumerable e => e.Cast<object?>().Count(),
                    _ => throw c.Error($"count needs a list, but got {Describe(value)}.", at),
                };
            case "join":
                {
                    if (value is not IEnumerable items || value is string) return Format(value);
                    var separator = Arg(0, ", ");
                    var joined = new StringBuilder();
                    var first = true;
                    foreach (var item in items)
                    {
                        // Counted before it is appended: a long separator between many items grows fast.
                        var part = Format(item);
                        c.Count(at);
                        c.Produce(part.Length + (first ? 0L : separator.Length), at);
                        if (!first) joined.Append(separator);
                        joined.Append(part);
                        first = false;
                    }
                    return joined.ToString();
                }
            case "number":
                return IsNumber(value)
                    ? Convert.ToDecimal(value, CultureInfo.InvariantCulture).ToString("N" + Math.Clamp(IntArg(0, 0), 0, 28), CultureInfo.CurrentCulture)   // a decimal has no more digits
                    : Format(value);
            case "date":
                {
                    var format = Arg(0, "d");
                    return value switch
                    {
                        DateTime d => d.ToString(format, CultureInfo.CurrentCulture),
                        DateTimeOffset d => d.ToString(format, CultureInfo.CurrentCulture),
                        DateOnly d => d.ToString(format, CultureInfo.CurrentCulture),
                        string str when DateTimeOffset.TryParse(str, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) => d.ToString(format, CultureInfo.CurrentCulture),
                        null => "",
                        _ => throw c.Error($"date needs a date, but got {Describe(value)}.", at),
                    };
                }
            case "nl2br":
                return new HtmlString(Encoder.Encode(Format(value)).Replace("&#xD;&#xA;", "<br>\n").Replace("&#xA;", "<br>\n"));
        }

        if (CustomFilters.TryGetValue(name, out var custom)) return custom(value, args);
        throw c.Error($"Unknown filter \"{name}\".", at);
    }

    // ---------- syntax tree ----------

    abstract class Node;
    sealed class TextNode(string text) : Node { public string Text = text; }
    sealed class EchoNode(Expr value, bool raw) : Node { public readonly Expr Value = value; public readonly bool Raw = raw; }
    sealed class IfNode : Node { public readonly List<(Expr? Condition, List<Node> Body)> Branches = []; }
    sealed class ForeachNode(string variable, Expr items) : Node
    {
        public readonly string Variable = variable;
        public readonly Expr Items = items;
        public readonly List<Node> Body = [];
        public List<Node>? Empty;
    }
    sealed class JumpNode(bool @continue, Expr? condition) : Node { public readonly bool Continue = @continue; public readonly Expr? Condition = condition; }

    abstract class Expr(int at, params IEnumerable<Expr> parts)
    {
        public readonly int At = at;
        /// <summary>How deeply evaluating it recurses.</summary>
        public readonly int Depth = 1 + parts.Select(p => p.Depth).DefaultIfEmpty().Max();
        public object? Eval(Context c)
        {
            c.Count(At);
            return Value(c);
        }
        protected abstract object? Value(Context c);
    }

    sealed class Literal(object? value, int at) : Expr(at) { protected override object? Value(Context c) => value; }
    sealed class Name(string name, int at) : Expr(at) { protected override object? Value(Context c) => Variable(name, At, c); }
    sealed class MemberExpr(Expr target, string name, int at) : Expr(at, target)
    {
        protected override object? Value(Context c) => Member(target.Eval(c), name, At, c);
    }
    sealed class IndexExpr(Expr target, Expr index, int at) : Expr(at, target, index)
    {
        protected override object? Value(Context c) => Index(target.Eval(c), index.Eval(c), At, c);
    }
    sealed class Not(Expr operand, int at) : Expr(at, operand) { protected override object? Value(Context c) => !Truthy(operand.Eval(c)); }
    sealed class Negate(Expr operand, int at) : Expr(at, operand)
    {
        protected override object? Value(Context c) => Arithmetic("-", 0L, operand.Eval(c), At, c);
    }
    sealed class Binary(string op, Expr left, Expr right, int at) : Expr(at, left, right)
    {
        protected override object? Value(Context c)
        {
            switch (op)
            {
                case "&&": return Truthy(left.Eval(c)) && Truthy(right.Eval(c));
                case "||": return Truthy(left.Eval(c)) || Truthy(right.Eval(c));
                case "??": return Unwrap(left.Eval(c)) ?? right.Eval(c);
            }
            var a = left.Eval(c);
            var b = right.Eval(c);
            switch (op)
            {
                case "==": return Equal(a, b);
                case "!=": return !Equal(a, b);
                case "<" or ">" or "<=" or ">=":
                    {
                        a = Unwrap(a);
                        b = Unwrap(b);
                        if (a == null || b == null) return false;
                        int compared;
                        try { compared = Compare(a, b); }
                        catch (InvalidOperationException e) { throw c.Error(e.Message, At); }
                        return op switch { "<" => compared < 0, ">" => compared > 0, "<=" => compared <= 0, _ => compared >= 0 };
                    }
                default: return Arithmetic(op, a, b, At, c);
            }
        }
    }
    sealed class Conditional(Expr condition, Expr then, Expr otherwise, int at) : Expr(at, condition, then, otherwise)
    {
        protected override object? Value(Context c) => Truthy(condition.Eval(c)) ? then.Eval(c) : otherwise.Eval(c);
    }
    sealed class FilterExpr(Expr value, string name, List<Expr> args, int at) : Expr(at, args.Prepend(value))
    {
        protected override object? Value(Context c) => ApplyFilter(name, value.Eval(c), args.Select(a => a.Eval(c)).ToArray(), At, c);
    }

    // ---------- parser ----------

    sealed class Parser(string source)
    {
        static readonly HashSet<string> Unsupported =
        [
            "csharp", "php", "include", "includeIf", "includeWhen", "includeUnless", "extends", "section", "yield", "push", "prepend", "stack",
            "once", "for", "while", "switch", "csrf", "method", "json", "class", "style", "can", "cannot", "auth", "guest", "env",
            "production", "error", "lang", "choice", "checked", "selected", "disabled", "readonly", "required",
        ];

        static readonly Regex ForeachPattern = new(@"^\s*(?:var\s+)?(?<name>[A-Za-z_]\w*)\s+in\s+(?<items>.+)$", RegexOptions.Singleline);

        sealed class Frame(string kind, int at, List<Node> body, Node? node)
        {
            public readonly string Kind = kind;
            public readonly int At = at;
            public List<Node> Body = body;
            public readonly Node? Node = node;
            public bool ElseSeen;
        }

        readonly string src = source.Replace("\r\n", "\n");
        readonly List<Frame> frames = [];
        readonly StringBuilder text = new();
        int pos;

        List<Node> Current => frames[^1].Body;

        void Open(Frame frame)
        {
            if (frames.Count > NestingLimit) throw Error(src, $"Blocks are nested too deeply (at most {NestingLimit} levels).", frame.At);
            frames.Add(frame);
        }

        public List<Node> Parse()
        {
            frames.Add(new Frame("root", 0, [], null));
            while (pos < src.Length)
            {
                if (At("{{--"))
                {
                    var end = src.IndexOf("--}}", pos + 4, StringComparison.Ordinal);
                    if (end < 0) throw Error(src, "Unclosed comment: expected --}}.", pos);
                    pos = end + 4;
                }
                else if (At("{{")) Echo("}}", 2, raw: false);
                else if (At("{!!")) Echo("!!}", 3, raw: true);
                else if (src[pos] == '@') Directive();
                else text.Append(src[pos++]);
            }
            Flush();
            if (frames.Count > 1)
            {
                var open = frames[^1];
                throw Error(src, $"@{open.Kind} is never closed (expected @end{open.Kind})." + Hint("end" + open.Kind), open.At);
            }
            return frames[0].Body;
        }

        bool At(string s) => string.CompareOrdinal(src, pos, s, 0, s.Length) == 0;

        void Flush()
        {
            if (text.Length == 0) return;
            Current.Add(new TextNode(text.ToString()));
            text.Clear();
        }

        void Echo(string close, int open, bool raw)
        {
            var start = pos;
            var end = FindClose(src, pos + open, close);
            if (end < 0) throw Error(src, $"Unclosed echo: expected {close}.", start);
            var body = src.Substring(pos + open, end - pos - open);
            if (body.Trim().Length == 0) throw Error(src, "Empty echo.", start);
            Flush();
            Current.Add(new EchoNode(new ExpressionParser(src, pos + open, end).ParseAll(), raw));
            pos = end + close.Length;
        }

        void Directive()
        {
            var at = pos;
            if (At("@@")) { text.Append('@'); pos += 2; return; }
            if (At("@{{")) { text.Append("{{"); pos += 3; return; }

            var nameEnd = pos + 1;
            while (nameEnd < src.Length && (char.IsLetterOrDigit(src[nameEnd]) || src[nameEnd] == '_')) nameEnd++;
            if (nameEnd == pos + 1 || char.IsDigit(src[pos + 1]) || (at > 0 && (char.IsLetterOrDigit(src[at - 1]) || src[at - 1] == '_')))
            {
                text.Append(src[pos++]);
                return;
            }
            var name = src.Substring(pos + 1, nameEnd - pos - 1);
            pos = nameEnd;

            if (!Handle(name, at))
            {
                if (Unsupported.Contains(name)) throw Error(src, $"@{name} is not available in string templates.", at);
                pos = at;
                text.Append(src[pos++]);
            }
        }

        (string Text, int Start, int End)? Args()
        {
            var i = pos;
            while (i < src.Length && (src[i] == ' ' || src[i] == '\t')) i++;
            if (i >= src.Length || src[i] != '(') return null;
            var close = FindClose(src, i + 1, ")");
            if (close < 0) throw Error(src, "Unbalanced parentheses.", i);
            pos = close + 1;
            return (src.Substring(i + 1, close - i - 1), i + 1, close);
        }

        Expr Condition(string name, int at)
        {
            var args = Args();
            if (args == null || args.Value.Text.Trim().Length == 0) throw Error(src, $"@{name} needs a condition: @{name}(...).", at);
            return new ExpressionParser(src, args.Value.Start, args.Value.End).ParseAll();
        }

        bool Handle(string name, int at)
        {
            switch (name)
            {
                case "if":
                case "unless":
                case "isset":
                case "empty" when NextIsParen():
                    {
                        var condition = Condition(name, at);
                        condition = name switch
                        {
                            "unless" => new Not(condition, condition.At),
                            "isset" => new Binary("!=", condition, new Literal(null, condition.At), condition.At),
                            "empty" => new Not(condition, condition.At),
                            _ => condition,
                        };
                        Block(at);
                        var node = new IfNode();
                        var body = new List<Node>();
                        node.Branches.Add((condition, body));
                        Current.Add(node);
                        Open(new Frame(name, at, body, node));
                        return true;
                    }
                case "elseif":
                    {
                        var frame = Expect(at, "@elseif", "if");
                        if (frame.ElseSeen) throw Error(src, "@elseif after @else.", at);
                        var condition = Condition(name, at);
                        Block(at);
                        frame.Body = [];
                        ((IfNode)frame.Node!).Branches.Add((condition, frame.Body));
                        return true;
                    }
                case "else":
                    {
                        var frame = Expect(at, "@else", "if", "unless", "isset", "empty");
                        if (frame.ElseSeen) throw Error(src, "Only one @else is allowed.", at);
                        Block(at);
                        frame.ElseSeen = true;
                        frame.Body = [];
                        ((IfNode)frame.Node!).Branches.Add((null, frame.Body));
                        return true;
                    }
                case "endif":
                case "endunless":
                case "endisset":
                case "endempty":
                case "endforeach":
                case "endforelse":
                    Block(at);
                    Expect(at, "@" + name, name[3..]);
                    frames.RemoveAt(frames.Count - 1);
                    return true;

                case "foreach":
                case "forelse":
                    {
                        var args = Args();
                        if (args == null) throw Error(src, $"@{name} needs \"item in items\": @{name} (var item in items).", at);
                        var match = ForeachPattern.Match(args.Value.Text);
                        if (!match.Success)
                        {
                            var hint = args.Value.Text.Contains(" as ") ? " Write @foreach (var item in items)." : "";
                            throw Error(src, $"@{name} needs \"item in items\"." + hint, at);
                        }
                        var itemsStart = args.Value.Start + match.Groups["items"].Index;
                        var items = new ExpressionParser(src, itemsStart, args.Value.End).ParseAll();
                        Block(at);
                        var node = new ForeachNode(match.Groups["name"].Value, items);
                        Current.Add(node);
                        Open(new Frame(name, at, node.Body, node));
                        return true;
                    }
                case "empty" when frames[^1] is { Kind: "forelse", ElseSeen: false }:
                    {
                        // @empty inside @forelse.
                        var frame = frames[^1];
                        Block(at);
                        frame.ElseSeen = true;
                        frame.Body = [];
                        ((ForeachNode)frame.Node!).Empty = frame.Body;
                        return true;
                    }
                case "break":
                case "continue":
                    {
                        if (!frames.Any(f => f.Kind is "foreach" or "forelse")) throw Error(src, $"@{name} outside a loop.", at);
                        var args = Args();
                        Expr? condition = args == null ? null : new ExpressionParser(src, args.Value.Start, args.Value.End).ParseAll();
                        Block(at);
                        Current.Add(new JumpNode(name == "continue", condition));
                        return true;
                    }
                case "verbatim":
                    {
                        var end = src.IndexOf("@endverbatim", pos, StringComparison.Ordinal);
                        if (end < 0) throw Error(src, "@verbatim is never closed (expected @endverbatim).", at);
                        text.Append(src, pos, end - pos);
                        pos = end + "@endverbatim".Length;
                        return true;
                    }
                default:
                    return false;
            }
        }

        bool NextIsParen()
        {
            var i = pos;
            while (i < src.Length && (src[i] == ' ' || src[i] == '\t')) i++;
            return i < src.Length && src[i] == '(';
        }

        /// <summary>
        /// A block directive alone on its line leaves no blank line behind: drop its indentation and line break, so
        /// plain-text templates come out clean.
        /// </summary>
        void Block(int at)
        {
            var lineStart = at;
            while (lineStart > 0 && src[lineStart - 1] is ' ' or '\t') lineStart--;
            var after = pos;
            while (after < src.Length && src[after] is ' ' or '\t') after++;
            var alone = (lineStart == 0 || src[lineStart - 1] == '\n') && (after == src.Length || src[after] == '\n');
            if (alone)
            {
                var indent = at - lineStart;
                if (indent > 0 && text.Length >= indent) text.Length -= indent;
                pos = after < src.Length ? after + 1 : after;
            }
            Flush();
        }

        Frame Expect(int at, string directive, params string[] kinds)
        {
            var top = frames[^1];
            if (!kinds.Contains(top.Kind))
                throw Error(src, top.Kind == "root"
                    ? $"{directive} without an open @{kinds[0]}." + Hint(kinds[0])
                    : $"{directive} found, but @{top.Kind} (line {LineOf(src, top.At)}) is still open.", at);
            return top;
        }

        /// <summary>A hint when the directive appears right after a letter, where it is plain text (like an email address).</summary>
        string Hint(string directive) => Regex.IsMatch(src, @"\w@" + directive + @"\b")
            ? $" Note: an @ right after a letter or digit is text, so put a space or line break before @{directive}."
            : "";

        public static int FindClose(string s, int from, string close)
        {
            var depth = 0;
            for (var i = from; i < s.Length; i++)
            {
                var c = s[i];
                if (c is '"' or '\'')
                {
                    var j = i + 1;
                    while (j < s.Length && s[j] != c) j += s[j] == '\\' ? 2 : 1;
                    i = j;
                    continue;
                }
                if (depth == 0 && string.CompareOrdinal(s, i, close, 0, close.Length) == 0) return i;
                if (c is '(' or '[' or '{') depth++;
                else if (c is ')' or ']' or '}' && depth > 0) depth--;
            }
            return -1;
        }

        public static int LineOf(string s, int at)
        {
            var line = 1;
            for (var i = 0; i < at && i < s.Length; i++) if (s[i] == '\n') line++;
            return line;
        }

        public static BladeTemplateException Error(string s, string message, int at)
        {
            at = Math.Min(at, s.Length);
            var lineStart = at == 0 ? 0 : s.LastIndexOf('\n', Math.Max(0, at - 1)) + 1;
            return new BladeTemplateException(message, LineOf(s, at), at - lineStart + 1);
        }
    }

    /// <summary>The sandboxed expression language: values, members, indexes, operators, and filters. No calls.</summary>
    sealed class ExpressionParser
    {
        readonly string src;
        readonly int end;
        int pos, nesting;

        public ExpressionParser(string src, int start, int end)
        {
            this.src = src;
            this.end = end;
            pos = start;
        }

        public Expr ParseAll()
        {
            var expr = Filtered();
            Skip();
            if (pos < end) throw Parser.Error(src, $"Unexpected \"{src[pos]}\".", pos);
            if (expr.Depth > DepthLimit) throw Parser.Error(src, "The expression is too long.", expr.At);
            return expr;
        }

        /// <summary>Parses something nested in the current expression; every way for the parser to recurse goes through here.</summary>
        Expr Nested(Func<Expr> parse)
        {
            if (++nesting > NestingLimit) throw Parser.Error(src, $"The expression is nested too deeply (at most {NestingLimit} levels).", pos);
            var expr = parse();
            nesting--;
            return expr;
        }

        void Skip()
        {
            while (pos < end && char.IsWhiteSpace(src[pos])) pos++;
        }

        bool Peek(string token)
        {
            Skip();
            return pos + token.Length <= end && string.CompareOrdinal(src, pos, token, 0, token.Length) == 0;
        }

        bool Accept(string token)
        {
            if (!Peek(token)) return false;
            pos += token.Length;
            return true;
        }

        bool AcceptWord(string word)
        {
            Skip();
            if (pos + word.Length > end || string.CompareOrdinal(src, pos, word, 0, word.Length) != 0) return false;
            var after = pos + word.Length;
            if (after < end && (char.IsLetterOrDigit(src[after]) || src[after] == '_')) return false;
            pos = after;
            return true;
        }

        void Expect(string token)
        {
            if (!Accept(token)) throw Parser.Error(src, pos < end ? $"Expected \"{token}\" but found \"{src[pos]}\"." : $"Expected \"{token}\".", pos);
        }

        Expr Filtered()
        {
            var expr = Ternary();
            while (Peek("|") && !Peek("||"))
            {
                pos++;
                Skip();
                var at = pos;
                var name = Identifier() ?? throw Parser.Error(src, "Expected a filter name after |.", at);
                var args = new List<Expr>();
                if (Accept("("))
                {
                    if (!Accept(")"))
                    {
                        do args.Add(Nested(Ternary)); while (Accept(","));
                        Expect(")");
                    }
                }
                else if (Accept(":"))
                {
                    do args.Add(Nested(Ternary)); while (Accept(","));
                }
                expr = new FilterExpr(expr, name, args, at);
            }
            return expr;
        }

        Expr Ternary()
        {
            var condition = Coalesce();
            if (Peek("?") && !Peek("??") && !Peek("?."))
            {
                var at = pos;
                pos++;
                var then = Nested(Ternary);
                Expect(":");
                return new Conditional(condition, then, Nested(Ternary), at);
            }
            return condition;
        }

        Expr Coalesce()
        {
            var left = Or();
            while (Peek("??")) { var at = pos; pos += 2; left = new Binary("??", left, Or(), at); }
            return left;
        }

        Expr Or()
        {
            var left = And();
            while (true)
            {
                Skip();
                var at = pos;
                if (Accept("||") || AcceptWord("or")) left = new Binary("||", left, And(), at);
                else return left;
            }
        }

        Expr And()
        {
            var left = Equality();
            while (true)
            {
                Skip();
                var at = pos;
                if (Accept("&&") || AcceptWord("and")) left = new Binary("&&", left, Equality(), at);
                else return left;
            }
        }

        Expr Equality()
        {
            var left = Relational();
            while (true)
            {
                Skip();
                var at = pos;
                if (Accept("==")) left = new Binary("==", left, Relational(), at);
                else if (Accept("!=")) left = new Binary("!=", left, Relational(), at);
                else return left;
            }
        }

        Expr Relational()
        {
            var left = Additive();
            while (true)
            {
                Skip();
                var at = pos;
                string? op = Accept("<=") ? "<=" : Accept(">=") ? ">=" : Accept("<") ? "<" : Accept(">") ? ">" : null;
                if (op == null) return left;
                left = new Binary(op, left, Additive(), at);
            }
        }

        Expr Additive()
        {
            var left = Multiplicative();
            while (true)
            {
                Skip();
                var at = pos;
                string? op = Accept("+") ? "+" : Accept("-") ? "-" : null;
                if (op == null) return left;
                left = new Binary(op, left, Multiplicative(), at);
            }
        }

        Expr Multiplicative()
        {
            var left = Unary();
            while (true)
            {
                Skip();
                var at = pos;
                string? op = Accept("*") ? "*" : Accept("/") ? "/" : Accept("%") ? "%" : null;
                if (op == null) return left;
                left = new Binary(op, left, Unary(), at);
            }
        }

        Expr Unary()
        {
            Skip();
            var at = pos;
            if (Peek("!") && !Peek("!=")) { pos++; return new Not(Nested(Unary), at); }
            if (AcceptWord("not")) return new Not(Nested(Unary), at);
            if (Accept("-")) return new Negate(Nested(Unary), at);
            return Postfix(Primary());
        }

        Expr Postfix(Expr expr)
        {
            while (true)
            {
                Skip();
                var at = pos;
                if (Accept("?.") || (Peek(".") && !char.IsDigit(pos + 1 < end ? src[pos + 1] : ' ') && Accept(".")))
                {
                    Skip();
                    var name = Identifier() ?? throw Parser.Error(src, "Expected a property name.", pos);
                    if (Peek("(")) throw Parser.Error(src, $"Method calls are not allowed in templates (\"{name}(...)\"). Use a filter or pass the value in the data.", at);
                    expr = new MemberExpr(expr, name, at);
                }
                else if (Accept("["))
                {
                    var index = Nested(Ternary);
                    Expect("]");
                    expr = new IndexExpr(expr, index, at);
                }
                else if (Peek("!") && !Peek("!=")) pos++;   // C#'s null-forgiving operator: harmless here
                else return expr;
            }
        }

        string? Identifier()
        {
            if (pos >= end || !(char.IsLetter(src[pos]) || src[pos] == '_')) return null;
            var start = pos;
            while (pos < end && (char.IsLetterOrDigit(src[pos]) || src[pos] == '_')) pos++;
            return src[start..pos];
        }

        Expr Primary()
        {
            Skip();
            var at = pos;
            if (pos >= end) throw Parser.Error(src, "Expected a value.", pos);
            var c = src[pos];

            if (c == '(')
            {
                pos++;
                var inner = Nested(Filtered);
                Expect(")");
                return inner;
            }
            if (c is '"' or '\'') return new Literal(StringLiteral(), at);
            if (char.IsDigit(c))
            {
                while (pos < end && (char.IsDigit(src[pos]) || src[pos] == '_')) pos++;
                var isDecimal = pos + 1 < end && src[pos] == '.' && char.IsDigit(src[pos + 1]);
                if (isDecimal)
                {
                    pos++;
                    while (pos < end && char.IsDigit(src[pos])) pos++;
                }
                var number = src[at..pos].Replace("_", "");
                if (pos < end && src[pos] is 'm' or 'M' or 'd' or 'D') pos++;
                return new Literal(isDecimal ? decimal.Parse(number, CultureInfo.InvariantCulture) : long.Parse(number, CultureInfo.InvariantCulture), at);
            }

            var name = Identifier() ?? throw Parser.Error(src, $"Unexpected \"{c}\".", at);
            switch (name)
            {
                case "true": return new Literal(true, at);
                case "false": return new Literal(false, at);
                case "null": return new Literal(null, at);
                case "new" or "typeof" or "nameof" or "default" or "sizeof" or "await":
                    throw Parser.Error(src, $"\"{name}\" is not allowed in templates.", at);
            }
            if (Peek("(")) throw Parser.Error(src, $"Function calls are not allowed in templates (\"{name}(...)\"). Use a filter: value | {name}.", at);
            return new Name(name, at);
        }

        string StringLiteral()
        {
            var quote = src[pos++];
            var sb = new StringBuilder();
            while (pos < end && src[pos] != quote)
            {
                var ch = src[pos++];
                if (ch == '\\' && pos < end)
                {
                    var next = src[pos++];
                    sb.Append(next switch { 'n' => '\n', 't' => '\t', 'r' => '\r', _ => next });
                }
                else sb.Append(ch);
            }
            if (pos >= end) throw Parser.Error(src, "Unclosed string.", pos);
            pos++;
            return sb.ToString();
        }
    }
}
