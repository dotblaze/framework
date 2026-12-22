// Blade templates for DotBlaze: translates resources/views/**/*.blade.html into Razor (.cshtml) at build time.
//
// This one file is used twice:
//  - compiled into DotBlaze (DOTBLAZE_RUNTIME is defined) so the tests can call BladeCompiler directly;
//  - compiled by MSBuild's RoslynCodeTaskFactory from build/DotBlaze.targets, which also includes the
//    DotBlazeCompileBlade task at the bottom of this file.
// It therefore sticks to APIs available in netstandard2.0.
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace DotBlaze.Build
{
    /// <summary>A syntax error in a Blade template, with its 1-based line and column.</summary>
#if DOTBLAZE_RUNTIME
    internal
#else
    public
#endif
    sealed class BladeException : Exception
    {
        public BladeException(string message, int line, int column, string code = "BLADE001") : base(message) { Line = line; Column = column; Code = code; }
        public int Line { get; }
        public int Column { get; }
        /// <summary>The build error code: BLADE001 for syntax, BLADE003 for a misplaced or misnamed single file component.</summary>
        public string Code { get; }
    }

    /// <summary>
    /// Translates Blade syntax into Razor that runs on <c>DotBlazePage</c>. Expressions stay C#. Line numbers are kept,
    /// so a compile error in the generated view points at the same line of the .blade.html file.
    /// </summary>
#if DOTBLAZE_RUNTIME
    internal
#else
    public
#endif
    sealed class BladeCompiler
    {
        sealed class Block
        {
            public Block(string kind, int at) { Kind = kind; At = at; }
            public string Kind;
            public int At;
            public int Id;
            public string Name = "";
            public bool CaseOpen;
            public bool EmptySeen;
            public int OutputStart;
            public string Arguments = "";
            public string Parent = "null";
            public string? Placeholder;
        }

        // Blocks that @else can continue.
        static readonly HashSet<string> Conditionals = new HashSet<string>
            { "if", "unless", "isset", "empty", "auth", "guest", "can", "cannot", "env", "production" };

        static readonly HashSet<string> Loops = new HashSet<string> { "foreach", "forelse", "for", "while" };

        // Razor directives passed through unchanged when they start a line.
        static readonly HashSet<string> RazorDirectives = new HashSet<string>
            { "model", "using", "inject", "inherits", "addTagHelper", "removeTagHelper", "tagHelperPrefix", "namespace", "attribute", "implements" };

        static readonly Regex SectionEnd = new Regex(@"(?<![\w@])@(endsection|stop|show|overwrite|append)\b");

        readonly string src;
        readonly string viewPath;
        readonly StringBuilder o = new StringBuilder();
        readonly List<Block> blocks = new List<Block>();
        readonly List<string> islands = new List<string>();
        readonly List<(int Start, int Length, string Text)> razorDirectives = new List<(int, int, string)>();
        int pos;
        int ids;
        bool extends;
        bool layout;

        // Positions of an @ that starts an attribute name (Alpine's and Vue's @click); empty without component tags.
        readonly HashSet<int> attributeNames;

        BladeCompiler(string source, string viewPath, bool componentTags)
        {
            src = source.Replace("\r\n", "\n");
            this.viewPath = viewPath;
            attributeNames = componentTags ? FindAttributeNames(src) : new HashSet<int>();
        }

        /// <summary>What an attribute name starts with instead of @ on an element with a tag helper; ComponentTagHelper restores the @.</summary>
        public const string AttributeAt = "&#64;";

        static readonly Regex ComponentTagHelpers = new Regex(@"^[ \t]*@addTagHelper[ \t]+""?(\*|DotBlaze\.(\*|ComponentTagHelper))[ \t]*,[ \t]*DotBlaze""?[ \t;]*\r?$", RegexOptions.Multiline);

        /// <summary>Whether a view (or a _ViewImports file) enables DotBlaze's component tags with <c>@addTagHelper *, DotBlaze</c>.</summary>
        public static bool AddsComponentTags(string source) => ComponentTagHelpers.IsMatch(source);

        /// <summary>
        /// Translate a Blade template to Razor. <paramref name="viewPath"/> (e.g. resources/views/post/Show.blade.html) keys @once blocks.
        /// <paramref name="componentTags"/>: the view has DotBlaze's tag helpers (from _ViewImports). Razor drops an attribute
        /// that starts with an escaped @ from an element with a tag helper, so those get another prefix.
        /// </summary>
        public static string Compile(string source, string viewPath = "view", bool componentTags = false) =>
            new BladeCompiler(source, viewPath, componentTags || AddsComponentTags(source)).Run();

        /// <summary>Validate without throwing or emitting files. Returns the first strict compiler error with original UTF-16 offsets.</summary>
        public static (int Start, int Length, string Message)? Validate(string source, string viewPath = "view")
        {
            try { Compile(source, viewPath); return null; }
            catch (BladeException error)
            {
                var start = 0;
                for (var line = 1; line < error.Line && start < source.Length; line++)
                {
                    var newline = source.IndexOf('\n', start);
                    start = newline < 0 ? source.Length : newline + 1;
                }
                start = Math.Min(source.Length, start + Math.Max(0, error.Column - 1));
                return (start, start < source.Length ? 1 : 0, error.Message);
            }
        }

        /// <summary>The folder whose views may be single file components (a top-level <c>@code { ... }</c> block).</summary>
        public const string LiveFolder = "resources/views/live/";

        static readonly Regex LiveFileName = new Regex("^[a-z][a-z0-9-]*$");

        /// <summary>
        /// Split a single file live component into its C# class and its Blade view. A view is one when <c>@code { ... }</c>
        /// comes before any markup, after optional <c>@using</c> and <c>@inherits</c> lines and Blade comments; otherwise <c>CSharp</c> is null
        /// and the view is returned unchanged. The class is <c>{rootNamespace}.LiveComponents.{PascalName}</c>; @inherits
        /// names its base class (default LiveComponent). The view keeps its line numbers and gets the class as @model, and
        /// <c>#line</c> directives point C# errors at the .blade.html file (<paramref name="sourcePath"/>).
        /// </summary>
        public static (string? CSharp, string Blade) SplitLiveComponent(string source, string viewPath, string rootNamespace, string? sourcePath = null)
        {
            var src = source.Replace("\r\n", "\n");
            var usings = new List<(string Text, int Line)>();
            string? baseClass = null;
            int inheritsStart = -1, inheritsEnd = -1;
            var i = 0;
            while (true)
            {
                while (i < src.Length && char.IsWhiteSpace(src[i])) i++;
                if (string.CompareOrdinal(src, i, "{{--", 0, 4) == 0)
                {
                    var end = src.IndexOf("--}}", i + 4, StringComparison.Ordinal);
                    if (end < 0) return (null, source);
                    i = end + 4;
                    continue;
                }
                if (StartsDirective(src, i, "using") || StartsDirective(src, i, "inherits"))
                {
                    var end = src.IndexOf('\n', i);
                    if (end < 0) end = src.Length;
                    var inherits = StartsDirective(src, i, "inherits");
                    var text = src.Substring(i + (inherits ? 9 : 6), end - i - (inherits ? 9 : 6)).Trim().TrimEnd(';').Trim();
                    if (inherits) { baseClass = text; inheritsStart = i; inheritsEnd = end; }
                    else usings.Add((text, LineAt(src, i)));
                    i = end;
                    continue;
                }
                break;
            }
            if (!StartsDirective(src, i, "code")) return (null, source);

            var codeAt = i;
            var open = i + 5;
            while (open < src.Length && char.IsWhiteSpace(src[open])) open++;
            if (open >= src.Length || src[open] != '{')
                return (null, source);

            var normalized = viewPath.Replace('\\', '/');
            var folder = normalized.LastIndexOf('/') + 1;
            var file = normalized.Substring(folder);
            if (!string.Equals(normalized.Substring(0, folder), LiveFolder, StringComparison.Ordinal))
                throw new BladeException($"A single file component (@code) must be directly in {LiveFolder.TrimEnd('/')}.", LineAt(src, codeAt), ColumnAt(src, codeAt), "BLADE003");
            var name = file.EndsWith(".blade.html", StringComparison.Ordinal) ? file.Substring(0, file.Length - ".blade.html".Length) : file;
            if (!LiveFileName.IsMatch(name))
                throw new BladeException($"A single file component needs a kebab-case file name (e.g. user-card.blade.html), not '{file}'.", LineAt(src, codeAt), ColumnAt(src, codeAt), "BLADE003");
            if (string.IsNullOrWhiteSpace(rootNamespace))
                throw new BladeException("A single file component needs the project's RootNamespace.", LineAt(src, codeAt), ColumnAt(src, codeAt), "BLADE003");

            var close = CodeBlockEnd(src, open + 1);
            if (close < 0) throw new BladeException("@code is never closed (expected a matching }).", LineAt(src, codeAt), ColumnAt(src, codeAt));

            var className = new StringBuilder();
            foreach (var part in name.Split('-'))
                if (part.Length > 0) className.Append(char.ToUpperInvariant(part[0])).Append(part.Substring(1));
            var ns = rootNamespace.Trim() + ".LiveComponents";
            var path = (sourcePath ?? viewPath).Replace("\\", "\\\\").Replace("\"", "\\\"");

            var cs = new StringBuilder();
            cs.Append("// <auto-generated/>\n// Generated by DotBlaze from ").Append(normalized).Append(". Edit that file instead.\n#nullable restore\n");
            // Usings inside the namespace, so they never duplicate the project's global usings.
            cs.Append("\nnamespace ").Append(ns).Append("\n{\n");
            if (!usings.Exists(u => u.Text == "DotBlaze")) cs.Append("    using DotBlaze;\n");
            foreach (var u in usings)
                cs.Append("#line ").Append(u.Line).Append(" \"").Append(path).Append("\"\n    using ").Append(u.Text).Append(";\n#line default\n");
            cs.Append("    [global::DotBlaze.LiveName(\"").Append(name).Append("\")]\n");
            cs.Append("    public partial class ").Append(className).Append(" : ");
            if (baseClass != null) cs.Append("\n#line ").Append(LineAt(src, inheritsStart)).Append(" \"").Append(path).Append("\"\n").Append(baseClass).Append("\n#line default\n");
            else cs.Append("global::DotBlaze.LiveComponent\n");
            cs.Append("    {\n#line ").Append(LineAt(src, open + 1)).Append(" \"").Append(path).Append("\"\n");
            cs.Append(src.Substring(open + 1, close - open - 1)).Append("\n#line default\n    }\n}\n");

            // The view: @inherits and @code become blank lines (the first one @model), so line numbers stay the same.
            var view = new StringBuilder(src);
            Blank(view, codeAt, close + 1);
            view.Insert(codeAt, "@model " + ns + "." + className);
            if (inheritsStart >= 0) Blank(view, inheritsStart, inheritsEnd);
            return (cs.ToString(), view.ToString());
        }

        static bool StartsDirective(string s, int i, string name) =>
            i < s.Length && s[i] == '@' && string.CompareOrdinal(s, i + 1, name, 0, name.Length) == 0
            && (i + 1 + name.Length >= s.Length || !IsWord(s[i + 1 + name.Length]));

        /// <summary>Replace a range with only its line breaks.</summary>
        static void Blank(StringBuilder s, int start, int end)
        {
            var lines = 0;
            for (var i = start; i < end; i++) if (s[i] == '\n') lines++;
            s.Remove(start, end - start).Insert(start, new string('\n', lines));
        }

        /// <summary>The index of the } that closes a C# block whose body starts at <paramref name="from"/>, or -1.</summary>
        static int CodeBlockEnd(string s, int from)
        {
            var depth = 0;
            for (var i = from; i < s.Length; i++)
            {
                var c = s[i];
                if (c == '/' && i + 1 < s.Length && s[i + 1] == '/') { var nl = s.IndexOf('\n', i); if (nl < 0) return -1; i = nl; continue; }
                if (c == '/' && i + 1 < s.Length && s[i + 1] == '*') { var end = s.IndexOf("*/", i + 2, StringComparison.Ordinal); if (end < 0) return -1; i = end + 1; continue; }
                if (c == '"' || c == '\'') { i = SkipString(s, i) - 1; continue; }
                if (c == '{') depth++;
                else if (c == '}') { if (depth == 0) return i; depth--; }
            }
            return -1;
        }

        static int LineAt(string s, int at)
        {
            var line = 1;
            for (var i = 0; i < at && i < s.Length; i++) if (s[i] == '\n') line++;
            return line;
        }

        static int ColumnAt(string s, int at) => at - (at <= 0 ? 0 : s.LastIndexOf('\n', Math.Min(at, s.Length) - 1) + 1) + 1;

        string Run()
        {
            while (pos < src.Length)
            {
                var c = src[pos];
                if (c == '{' && At("{{--")) Comment();
                else if (c == '{' && At("{{")) Echo("}}", raw: false);
                else if (c == '{' && At("{!!")) Echo("!!}", raw: true);
                else if (c == '@') Directive();
                else { Text(c); pos++; }
            }

            if (blocks.Count > 0)
            {
                var open = blocks[blocks.Count - 1];
                throw Error($"@{open.Kind} is never closed (expected @{EndOf(open.Kind)})." + Hint(EndOf(open.Kind)), open.At);
            }

            if (islands.Count > 0)
            {
                var body = o.ToString();
                for (var i = razorDirectives.Count - 1; i >= 0; i--)
                    body = body.Remove(razorDirectives[i].Start, razorDirectives[i].Length);
                o.Clear();
                foreach (var directive in razorDirectives) o.Append(directive.Text).Append('\n');
                foreach (var island in islands) o.Append(island);
                o.Append("@if (!Blade.IslandRequest) {<text>").Append(body)
                    .Append("</text>} else { await Blade.RenderIslands(); }");
            }

            // Blade semantics: a view without @extends has no layout, even if _ViewStart sets one.
            if (!extends && !viewPath.EndsWith("_ViewImports.blade.html", StringComparison.Ordinal))
                o.Append("@{ Layout = null; }");
            // A view that uses @yield is a layout: content outside the child's sections, and sections it does not
            // yield, are ignored instead of failing the render as they would in Razor.
            if (layout) o.Append("@{ Blade.AsLayout(); }");
            return o.ToString();
        }

        bool At(string s) => string.CompareOrdinal(src, pos, s, 0, s.Length) == 0;

        void Text(char c)
        {
            if (Top is { Kind: "switch", CaseOpen: false } && !char.IsWhiteSpace(c))
                throw Error("Only @case and @default may appear directly inside @switch.", pos);
            o.Append(c == '@' ? EscapedAt(pos) : c.ToString());
        }

        string EscapedAt(int at) => attributeNames.Contains(at) ? AttributeAt : "@@";

        /// <summary>Find each @ that starts an attribute name in a start tag, outside values, echoes, directive arguments, comments and scripts.</summary>
        HashSet<int> FindAttributeNames(string s)
        {
            var found = new HashSet<int>();
            var i = 0;
            // Skip what is not markup at i: Blade comments, echoes, C# blocks and directive arguments. False when there is none.
            bool SkipBlade()
            {
                int To(string close, int from) { var end = s.IndexOf(close, from, StringComparison.Ordinal); return end < 0 ? s.Length : end + close.Length; }
                if (string.CompareOrdinal(s, i, "{{--", 0, 4) == 0) { i = To("--}}", i + 4); return true; }
                if (string.CompareOrdinal(s, i, "{!!", 0, 3) == 0) { i = To("!!}", i + 3); return true; }
                if (string.CompareOrdinal(s, i, "{{", 0, 2) == 0) { var end = FindClose(i + 2, "}}"); i = end < 0 ? s.Length : end + 2; return true; }
                if (s[i] != '@' || (i > 0 && (IsWord(s[i - 1]) || s[i - 1] == '@'))) return false;
                var nameEnd = i + 1;
                while (nameEnd < s.Length && IsWord(s[nameEnd])) nameEnd++;
                if (nameEnd == i + 1) return false;
                var name = s.Substring(i + 1, nameEnd - i - 1);
                var args = nameEnd;
                while (args < s.Length && (s[args] == ' ' || s[args] == '\t')) args++;
                if (args < s.Length && s[args] == '(') { var end = FindClose(args + 1, ")"); i = end < 0 ? s.Length : end + 1; return true; }
                if (name == "csharp" || name == "php") { i = To("@end" + name, nameEnd); return true; }
                return false;
            }

            while (i < s.Length)
            {
                if (SkipBlade()) continue;
                if (string.CompareOrdinal(s, i, "<!--", 0, 4) == 0) { var end = s.IndexOf("-->", i + 4, StringComparison.Ordinal); i = end < 0 ? s.Length : end + 3; continue; }
                if (s[i] != '<' || i + 1 >= s.Length || !char.IsLetter(s[i + 1])) { i++; continue; }

                var tagStart = ++i;
                while (i < s.Length && !char.IsWhiteSpace(s[i]) && s[i] != '>' && s[i] != '/') i++;
                var tag = s.Substring(tagStart, i - tagStart).ToLowerInvariant();
                while (i < s.Length && s[i] != '>')
                {
                    // @@click is the escaped form of @click.
                    if (s[i] == '@' && char.IsWhiteSpace(s[i - 1]))
                    {
                        var name = i + (i + 1 < s.Length && s[i + 1] == '@' ? 2 : 1);
                        if (name < s.Length && IsWord(s[name])) found.Add(i);
                    }
                    if (SkipBlade()) continue;
                    if (s[i] == '=')
                    {
                        i++;
                        while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
                        if (i < s.Length && (s[i] == '"' || s[i] == '\''))
                        {
                            var quote = s[i++];
                            // Quotes inside an echo or a directive's arguments do not end the value.
                            while (i < s.Length && s[i] != quote) if (!SkipBlade()) i++;
                            i++;
                        }
                        continue;
                    }
                    i++;
                }
                if (tag == "script" || tag == "style")
                {
                    var end = s.IndexOf("</" + tag, Math.Min(i, s.Length), StringComparison.OrdinalIgnoreCase);
                    i = end < 0 ? s.Length : end;
                }
            }
            return found;
        }

        Block? Top => blocks.Count == 0 ? null : blocks[blocks.Count - 1];

        void Comment()
        {
            var end = src.IndexOf("--}}", pos + 4, StringComparison.Ordinal);
            if (end < 0) throw Error("Unclosed comment: expected --}}.", pos);
            // Keep the line breaks so line numbers still match.
            for (var i = pos; i < end; i++) if (src[i] == '\n') o.Append('\n');
            pos = end + 4;
        }

        void Echo(string close, bool raw)
        {
            var start = pos;
            var open = raw ? 3 : 2;
            var end = FindClose(pos + open, close);
            if (end < 0) throw Error($"Unclosed echo: expected {close}.", start);
            var expr = src.Substring(pos + open, end - pos - open).Trim();
            if (expr.Length == 0) throw Error("Empty echo.", start);
            o.Append(raw ? "@(Blade.Raw(" + Expr(expr) + "))" : "@(" + Expr(expr) + ")");
            pos = end + close.Length;
        }

        void Directive()
        {
            var at = pos;
            // @@ escapes a directive: @@if prints @if.
            if (At("@@")) { o.Append(EscapedAt(pos)); pos += 2; return; }
            // @{{ ... }} prints the braces for a JavaScript framework.
            if (At("@{{")) { o.Append("{{"); pos += 3; return; }

            var nameStart = pos + 1;
            var nameEnd = nameStart;
            while (nameEnd < src.Length && IsWord(src[nameEnd])) nameEnd++;
            // Like Blade, an @ right after a letter (an email address) or without a name is plain text.
            if (nameEnd == nameStart || char.IsDigit(src[nameStart]) || (at > 0 && IsWord(src[at - 1])))
            {
                Text('@');
                pos++;
                return;
            }

            var name = src.Substring(nameStart, nameEnd - nameStart);
            pos = nameEnd;
            if (!Handle(name, at))
            {
                // Unknown directive (e.g. Alpine's @click): plain text.
                pos = at;
                Text('@');
                pos++;
            }
        }

        /// <summary>The (...) after a directive, or null if there is none. Only consumed when present.</summary>
        string? Args()
        {
            var i = pos;
            while (i < src.Length && (src[i] == ' ' || src[i] == '\t')) i++;
            if (i >= src.Length || src[i] != '(') return null;
            var close = FindClose(i + 1, ")");
            if (close < 0) throw Error("Unbalanced parentheses.", i);
            pos = close + 1;
            return src.Substring(i + 1, close - i - 1);
        }

        string Required(string name, int at)
        {
            var args = Args();
            if (args == null || args.Trim().Length == 0) throw Error($"@{name} needs arguments: @{name}(...).", at);
            return args.Trim();
        }

        bool Handle(string name, int at)
        {
            switch (name)
            {
                case "island":
                    {
                        if (blocks.Exists(b => b.Kind != "island"))
                            throw Error("@island cannot be inside a loop, conditional, or other Blade block.", at);
                        var args = Args();
                        var parent = Top;
                        var block = Open(name, at, "");
                        block.Id = ++ids;
                        block.Name = viewPath + "#island-" + block.Id;
                        block.Parent = parent == null ? "null" : Quote(parent.Name);
                        block.Arguments = args == null || args.Trim().Length == 0 ? "" : ", " + Expr(args);
                        block.OutputStart = o.Length;
                        return true;
                    }
                case "endisland":
                    {
                        var block = Close(at, "island", emit: false);
                        var body = o.ToString(block.OutputStart, o.Length - block.OutputStart);
                        o.Length = block.OutputStart;
                        var bodyName = "__bladeIsland" + block.Id;
                        var placeholderName = block.Placeholder == null ? "null" : bodyName + "Placeholder";
                        islands.Add("@{ async global::System.Threading.Tasks.Task " + bodyName + "() {<text>" + body
                            + "</text> await global::System.Threading.Tasks.Task.CompletedTask; } "
                            + (placeholderName == "null" ? "" : "async global::System.Threading.Tasks.Task " + placeholderName
                                + "() {<text>" + block.Placeholder + "</text> await global::System.Threading.Tasks.Task.CompletedTask; } ")
                            + "Blade.RegisterIsland(" + Quote(block.Name) + ", " + block.Parent + ", " + bodyName + ", "
                            + placeholderName + block.Arguments + "); }");
                        o.Append("@{ await Blade.RenderIsland(" + Quote(block.Name) + "); }");
                        return true;
                    }
                case "placeholder":
                    {
                        var island = Expect(at, "@placeholder", "island");
                        if (island.Placeholder != null) throw Error("An island can have only one @placeholder.", at);
                        var block = Open(name, at, "");
                        block.OutputStart = o.Length;
                        return true;
                    }
                case "endplaceholder":
                    {
                        var block = Close(at, "placeholder", emit: false);
                        var body = o.ToString(block.OutputStart, o.Length - block.OutputStart);
                        o.Length = block.OutputStart;
                        Top!.Placeholder = body;
                        return true;
                    }

                // Conditionals
                case "if": Open("if", at, "@if (" + Expr(Required(name, at)) + ") {<text>"); return true;
                case "elseif":
                    {
                        var args = Required(name, at);
                        Expect(at, "@elseif", "if");
                        o.Append("</text>} else if (" + Expr(args) + ") {<text>");
                        return true;
                    }
                case "else":
                    if (Top == null || !Conditionals.Contains(Top.Kind)) throw Error("@else without an open @if.", at);
                    o.Append("</text>} else {<text>");
                    return true;
                case "unless": Open(name, at, "@if (!(" + Expr(Required(name, at)) + ")) {<text>"); return true;
                case "isset": Open(name, at, "@if ((" + Expr(Required(name, at)) + ") is not null) {<text>"); return true;
                case "empty":
                    {
                        var args = Args();
                        if (args != null) { Open(name, at, "@if (Blade.IsEmpty(" + Expr(args) + ")) {<text>"); return true; }
                        // @empty inside @forelse.
                        if (Top is not { Kind: "forelse", EmptySeen: false } loop) return false;
                        loop.EmptySeen = true;
                        o.Append("</text>}@if (__bladeEmpty" + loop.Id + ") {<text>");
                        return true;
                    }
                case "auth": NoGuard(name, at); Open(name, at, "@if (global::DotBlaze.Auth.Check()) {<text>"); return true;
                case "guest": NoGuard(name, at); Open(name, at, "@if (global::DotBlaze.Auth.Guest()) {<text>"); return true;
                case "can": Open(name, at, "@if (await Can(" + Expr(Required(name, at)) + ")) {<text>"); return true;
                case "cannot": Open(name, at, "@if (await Cannot(" + Expr(Required(name, at)) + ")) {<text>"); return true;
                case "elsecan":
                case "elsecannot":
                    {
                        var args = Required(name, at);
                        Expect(at, "@" + name, "can", "cannot");
                        o.Append("</text>} else if (await " + (name == "elsecan" ? "Can(" : "Cannot(") + Expr(args) + ")) {<text>");
                        return true;
                    }
                case "env": Open(name, at, "@if (Blade.Env(" + Expr(Required(name, at)) + ")) {<text>"); return true;
                case "production": Open(name, at, "@if (Blade.Env(\"production\")) {<text>"); return true;
                case "error":
                    {
                        var args = Args();
                        if (args == null) return false;
                        Open(name, at, "@foreach (var message in Blade.ErrorFor(" + Expr(args) + ")) {<text>");
                        return true;
                    }

                case "endif": Close(at, "if"); return true;
                case "endunless":
                case "endisset":
                case "endempty":
                case "endauth":
                case "endguest":
                case "endcan":
                case "endcannot":
                case "endenv":
                case "endproduction":
                case "enderror":
                case "endforeach":
                case "endforelse":
                case "endfor":
                case "endwhile":
                case "endonce":
                    Close(at, name.Substring(3));
                    return true;

                // Loops
                case "foreach":
                    {
                        var (decl, items) = ForeachParts(Required(name, at), at);
                        Open(name, at, "@foreach (" + decl + " in Blade.Each(" + items + ")) {<text>");
                        return true;
                    }
                case "forelse":
                    {
                        var (decl, items) = ForeachParts(Required(name, at), at);
                        var block = Open(name, at, "");
                        block.Id = ++ids;
                        o.Append("@{ var __bladeEmpty" + block.Id + " = true; }@foreach (" + decl + " in Blade.Each(" + items + ")) { __bladeEmpty"
                                 + block.Id + " = false; <text>");
                        return true;
                    }
                case "for": Open(name, at, "@for (" + Expr(Required(name, at)) + ") {<text>"); return true;
                case "while": Open(name, at, "@while (" + Expr(Required(name, at)) + ") {<text>"); return true;
                case "break":
                case "continue":
                    {
                        var args = Args();
                        if (args == null && name == "break" && Top is { Kind: "switch", CaseOpen: true } sw)
                        {
                            sw.CaseOpen = false;
                            o.Append("</text> break;");
                            return true;
                        }
                        if (!blocks.Exists(b => Loops.Contains(b.Kind))) throw Error($"@{name} outside a loop.", at);
                        o.Append(args == null ? "@{ " + name + "; }" : "@if (" + Expr(args) + ") { " + name + "; }");
                        return true;
                    }

                // Switch
                case "switch": Open(name, at, "@switch (" + Expr(Required(name, at)) + ") {"); return true;
                case "case":
                case "default":
                    {
                        var value = name == "case" ? Required(name, at) : null;
                        var sw = Expect(at, "@" + name, "switch");
                        if (sw.CaseOpen) o.Append("</text> break; ");
                        o.Append(value == null ? "default: <text>" : "case " + Expr(value) + ": <text>");
                        sw.CaseOpen = true;
                        return true;
                    }
                case "endswitch":
                    {
                        var sw = Expect(at, "@endswitch", "switch");
                        if (sw.CaseOpen) o.Append("</text> break; ");
                        o.Append('}');
                        blocks.RemoveAt(blocks.Count - 1);
                        return true;
                    }

                // Layouts
                case "extends":
                    if (blocks.Count > 0) throw Error("@extends must not be inside a block.", at);
                    o.Append("@{ Layout = " + ViewName(Required(name, at)) + "; }");
                    extends = true;
                    return true;
                case "section":
                    {
                        var parts = Split(Required(name, at), 2);
                        var section = SectionName(parts[0], at);
                        if (blocks.Count > 0) throw Error("@section must not be inside a block.", at);
                        if (parts.Count == 2)
                        {
                            o.Append("@section " + section + " {@(" + Expr(parts[1]) + ")}");
                            return true;
                        }
                        var end = SectionEnd.Match(src, pos);
                        if (!end.Success) throw Error("@section is never closed (expected @endsection or @show).", at);
                        if (end.Groups[1].Value == "show")
                        {
                            // A section with default content in a layout: the child's section replaces it.
                            layout = true;
                            Open("show", at, "@if (Blade.HasSection(\"" + section + "\")) {<text>@(await Blade.Yield(\"" + section
                                             + "\"))</text>} else {<text>");
                        }
                        else Open(name, at, "@section " + section + " {");
                        return true;
                    }
                case "endsection":
                case "stop":
                case "overwrite":
                case "append":
                    Expect(at, "@" + name, "section");
                    blocks.RemoveAt(blocks.Count - 1);
                    o.Append('}');
                    return true;
                case "show":
                    Close(at, "show");
                    return true;
                case "yield":
                    {
                        var parts = Split(Required(name, at), 2);
                        var section = SectionName(parts[0], at);
                        layout = true;
                        o.Append("@(await Blade.Yield(\"" + section + "\"" + (parts.Count == 2 ? ", " + Expr(parts[1]) : "") + "))");
                        return true;
                    }

                // Includes
                case "include":
                    {
                        var parts = Split(Required(name, at), 2);
                        o.Append("@(" + Partial(parts, 0) + ")");
                        return true;
                    }
                case "includeIf":
                    {
                        var parts = Split(Required(name, at), 2);
                        o.Append("@(await Blade.IncludeIf(Html, " + ViewName(parts[0]) + (parts.Count == 2 ? ", " + Expr(parts[1]) : "") + "))");
                        return true;
                    }
                case "includeWhen":
                case "includeUnless":
                    {
                        var parts = Split(Required(name, at), 3);
                        if (parts.Count < 2) throw Error($"@{name} needs a condition and a view: @{name}(condition, \"view\").", at);
                        var condition = name == "includeWhen" ? Expr(parts[0]) : "!(" + Expr(parts[0]) + ")";
                        o.Append("@if (" + condition + ") {<text>@(" + Partial(parts, 1) + ")</text>}");
                        return true;
                    }

                // Stacks
                case "push":
                case "prepend":
                    {
                        var block = Open(name, at, "@{ Blade.BeginPush(); }");
                        block.Name = Literal(Required(name, at), at, "stack name");
                        return true;
                    }
                case "endpush":
                case "endprepend":
                    {
                        var block = Close(at, name.Substring(3), emit: false);
                        o.Append("@{ Blade.EndPush(" + Quote(block.Name) + (block.Kind == "prepend" ? ", prepend: true" : "") + "); }");
                        return true;
                    }
                case "stack": o.Append("@(Blade.Stack(" + Quote(Literal(Required(name, at), at, "stack name")) + "))"); return true;
                case "once":
                    {
                        var block = Open(name, at, "");
                        block.Id = ++ids;
                        o.Append("@if (Blade.Once(" + Quote(viewPath + "#" + block.Id) + ")) {<text>");
                        return true;
                    }

                // Raw C# and raw text
                case "csharp":
                // Blade's name, kept so views written for Laravel habits still compile.
                case "php":
                    {
                        var args = Args();
                        if (args != null) { o.Append("@{ " + args + "; }"); return true; }
                        var close = "@end" + name;
                        var end = src.IndexOf(close, pos, StringComparison.Ordinal);
                        if (end < 0) throw Error($"@{name} is never closed (expected {close}).", at);
                        o.Append("@{" + src.Substring(pos, end - pos) + "}");
                        pos = end + close.Length;
                        return true;
                    }
                case "verbatim":
                    {
                        var end = src.IndexOf("@endverbatim", pos, StringComparison.Ordinal);
                        if (end < 0) throw Error("@verbatim is never closed (expected @endverbatim).", at);
                        for (var i = pos; i < end; i++) o.Append(src[i] == '@' ? EscapedAt(i) : src[i].ToString());
                        pos = end + "@endverbatim".Length;
                        return true;
                    }

                // Forms and helpers
                case "csrf": o.Append("@(Csrf())"); return true;
                case "method": o.Append("@(Method(" + Expr(Required(name, at)) + "))"); return true;
                case "json": o.Append("@(Blade.Json(" + Expr(Required(name, at)) + "))"); return true;
                case "lang": o.Append("@(global::DotBlaze.Support.Functions.__(" + Expr(Required(name, at)) + "))"); return true;
                case "choice": o.Append("@(global::DotBlaze.Support.Functions.TransChoice(" + Expr(Required(name, at)) + "))"); return true;
                case "checked":
                case "selected":
                case "disabled":
                case "readonly":
                case "required":
                    {
                        // Without arguments (@disabled alone) it is not Blade's directive: leave it alone.
                        var args = Args();
                        if (args == null) return false;
                        o.Append(name + "=\"@(" + Expr(args) + ")\"");
                        return true;
                    }
                case "class":
                case "style":
                    {
                        var args = Args();
                        if (args == null) return false;
                        o.Append(name + "=\"@(Blade." + (name == "class" ? "Class(" : "Style(") + Expr(args) + "))\"");
                        return true;
                    }

                default:
                    if (RazorDirectives.Contains(name) && StartsLine(at))
                    {
                        if (blocks.Exists(b => b.Kind == "island")) throw Error("Razor directives must be outside @island.", at);
                        // @model, @using, @inject, ...: Razor's own directives, copied as they are.
                        var end = src.IndexOf('\n', pos);
                        if (end < 0) end = src.Length;
                        var directive = "@" + name + src.Substring(pos, end - pos);
                        razorDirectives.Add((o.Length, directive.Length, directive));
                        o.Append(directive);
                        pos = end;
                        return true;
                    }
                    return false;
            }
        }

        string Partial(List<string> parts, int first) =>
            "await Html.PartialAsync(" + ViewName(parts[first]) + (parts.Count > first + 1 ? ", " + Expr(parts[first + 1]) : "") + ")";

        void NoGuard(string name, int at)
        {
            if (Args() != null) throw Error($"@{name} does not take a guard in DotBlaze.", at);
        }

        Block Open(string kind, int at, string code)
        {
            var block = new Block(kind, at);
            blocks.Add(block);
            o.Append(code);
            return block;
        }

        Block Expect(int at, string directive, params string[] kinds)
        {
            var top = Top;
            if (top == null || Array.IndexOf(kinds, top.Kind) < 0)
                throw Error(top == null
                    ? $"{directive} without an open @{kinds[0]}." + Hint(kinds[0])
                    : $"{directive} found, but @{top.Kind} (line {LineOf(top.At)}) is still open.", at);
            return top;
        }

        Block Close(int at, string kind, bool emit = true)
        {
            var block = Expect(at, "@end" + (kind == "show" ? "section" : kind), kind);
            blocks.RemoveAt(blocks.Count - 1);
            if (kind == "forelse" && !block.EmptySeen) o.Append("</text>}");
            else if (emit) o.Append("</text>}");
            return block;
        }

        /// <summary>A hint when the directive appears right after a letter, where it is plain text (like an email address).</summary>
        string Hint(string directive) => Regex.IsMatch(src, @"\w@" + directive + @"\b")
            ? $" Note: an @ right after a letter or digit is text, so put a space or line break before @{directive}."
            : "";

        static string EndOf(string kind) => kind switch
        {
            "section" => "endsection",
            "show" => "show",
            "switch" => "endswitch",
            _ => "end" + kind,
        };

        bool StartsLine(int at)
        {
            for (var i = at - 1; i >= 0 && src[i] != '\n'; i--)
                if (src[i] != ' ' && src[i] != '\t') return false;
            return true;
        }

        (string Declaration, string Items) ForeachParts(string args, int at)
        {
            var i = FindKeyword(args, "in");
            if (i < 0)
            {
                var hint = FindKeyword(args, "as") >= 0 ? " Use C# syntax: @foreach (var user in users)." : "";
                throw Error("@foreach needs \"declaration in items\"." + hint, at);
            }
            return (args.Substring(0, i).Trim(), Expr(args.Substring(i + 2).Trim()));
        }

        /// <summary>Position of a top-level keyword surrounded by whitespace, or -1.</summary>
        static int FindKeyword(string s, string keyword)
        {
            var depth = 0;
            for (var i = 0; i < s.Length; i++)
            {
                var c = s[i];
                if (c == '"' || c == '\'') { i = SkipString(s, i) - 1; continue; }
                if (c == '(' || c == '[' || c == '{') depth++;
                else if (c == ')' || c == ']' || c == '}') depth--;
                else if (depth == 0 && i > 0 && char.IsWhiteSpace(s[i - 1]) && string.CompareOrdinal(s, i, keyword, 0, keyword.Length) == 0
                         && i + keyword.Length < s.Length && char.IsWhiteSpace(s[i + keyword.Length]))
                    return i;
            }
            return -1;
        }

        /// <summary>Split arguments at top-level commas into at most <paramref name="max"/> parts.</summary>
        static List<string> Split(string args, int max)
        {
            var parts = new List<string>();
            var depth = 0;
            var start = 0;
            for (var i = 0; i < args.Length && parts.Count < max - 1; i++)
            {
                var c = args[i];
                if (c == '"' || c == '\'') { i = SkipString(args, i) - 1; continue; }
                if (c == '(' || c == '[' || c == '{') depth++;
                else if (c == ')' || c == ']' || c == '}') depth--;
                else if (c == ',' && depth == 0) { parts.Add(args.Substring(start, i - start).Trim()); start = i + 1; }
            }
            parts.Add(args.Substring(start).Trim());
            return parts;
        }

        /// <summary>Index of <paramref name="close"/> at nesting depth 0 from <paramref name="from"/>, skipping strings; -1 if none.</summary>
        int FindClose(int from, string close)
        {
            var depth = 0;
            for (var i = from; i < src.Length; i++)
            {
                var c = src[i];
                if (c == '"' || c == '\'') { i = SkipString(src, i) - 1; continue; }
                if (depth == 0 && string.CompareOrdinal(src, i, close, 0, close.Length) == 0) return i;
                if (c == '(' || c == '[' || c == '{') depth++;
                else if ((c == ')' || c == ']' || c == '}') && depth > 0) depth--;
            }
            return -1;
        }

        /// <summary>Index just after the string or char literal starting at <paramref name="i"/>.</summary>
        static int SkipString(string s, int i)
        {
            var quote = s[i];
            if (quote == '"' && string.CompareOrdinal(s, i, "\"\"\"", 0, 3) == 0)
            {
                var end = s.IndexOf("\"\"\"", i + 3, StringComparison.Ordinal);
                return end < 0 ? s.Length : end + 3;
            }
            var verbatim = quote == '"' && i > 0 && (s[i - 1] == '@' || (i > 1 && s[i - 1] == '$' && s[i - 2] == '@'));
            for (var j = i + 1; j < s.Length; j++)
            {
                if (s[j] == '\n' && quote == '\'') return i + 1; // an apostrophe in text, not a literal
                if (!verbatim && s[j] == '\\') { j++; continue; }
                if (s[j] == quote)
                {
                    if (verbatim && j + 1 < s.Length && s[j + 1] == quote) { j++; continue; }
                    return j + 1;
                }
            }
            return s.Length;
        }

        /// <summary>
        /// A C# expression, with Blade-style single-quoted strings ('layouts.app') turned into C# strings. Char literals ('a', '\n') stay.
        /// </summary>
        static string Expr(string expr)
        {
            if (expr.IndexOf('\'') < 0) return expr;
            var sb = new StringBuilder();
            for (var i = 0; i < expr.Length; i++)
            {
                var c = expr[i];
                if (c != '"' && c != '\'') { sb.Append(c); continue; }
                var end = SkipString(expr, i);
                var literal = expr.Substring(i, end - i);
                if (c == '\'' && literal.Length >= 2 && literal[literal.Length - 1] == '\'' && !IsCharLiteral(literal))
                    literal = Quote(Unescape(literal.Substring(1, literal.Length - 2)));
                sb.Append(literal);
                i = end - 1;
            }
            return sb.ToString();
        }

        static bool IsCharLiteral(string literal)
        {
            var body = literal.Substring(1, literal.Length - 2);
            return body.Length == 1 || (body.Length >= 2 && body[0] == '\\' && (body.Length == 2 || body[1] == 'u' || body[1] == 'x' || body[1] == 'U'));
        }

        static string Unescape(string body) => body.Replace("\\'", "'").Replace("\\\\", "\\");

        static string Quote(string value) => "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";

        /// <summary>The value of a string literal argument ('name' or "name").</summary>
        string Literal(string arg, int at, string what)
        {
            var value = TryLiteral(arg);
            if (value == null) throw Error($"The {what} must be a string literal, like \"scripts\".", at);
            return value;
        }

        static string? TryLiteral(string arg)
        {
            arg = arg.Trim();
            if (arg.Length < 2) return null;
            var q = arg[0];
            if ((q != '"' && q != '\'') || arg[arg.Length - 1] != q || SkipString(arg, 0) != arg.Length) return null;
            var body = arg.Substring(1, arg.Length - 2);
            return q == '\'' ? Unescape(body) : body.Replace("\\\"", "\"").Replace("\\\\", "\\");
        }

        string SectionName(string arg, int at)
        {
            var name = Literal(arg, at, "section name");
            var sb = new StringBuilder();
            foreach (var c in name) sb.Append(IsWord(c) ? c : '_');
            if (sb.Length == 0 || char.IsDigit(sb[0])) sb.Insert(0, '_');
            return sb.ToString();
        }

        /// <summary>
        /// A view name as Razor expects it: Blade's dots become folders ('layouts.app' → "layouts/app",
        /// 'courier::mail.welcome' → "courier::mail/welcome"). Paths ("/resources/...", "x.blade.html") are kept.
        /// </summary>
        static string ViewName(string arg)
        {
            var literal = TryLiteral(arg);
            if (literal == null) return "global::DotBlaze.BladeRuntime.ViewName(" + Expr(arg) + ")";
            return Quote(BladeViewName(literal));
        }

        public static string BladeViewName(string name)
        {
            if (name.StartsWith("/", StringComparison.Ordinal) || name.StartsWith("~/", StringComparison.Ordinal)
                || name.EndsWith(".blade.html", StringComparison.Ordinal)
                || name.EndsWith(".cshtml", StringComparison.Ordinal)) return name;
            var ns = name.IndexOf("::", StringComparison.Ordinal);
            return ns < 0 ? name.Replace('.', '/') : name.Substring(0, ns + 2) + name.Substring(ns + 2).Replace('.', '/');
        }

        static bool IsWord(char c) => char.IsLetterOrDigit(c) || c == '_';

        int LineOf(int at)
        {
            var line = 1;
            for (var i = 0; i < at && i < src.Length; i++) if (src[i] == '\n') line++;
            return line;
        }

        BladeException Error(string message, int at)
        {
            var lineStart = at <= 0 ? 0 : src.LastIndexOf('\n', Math.Min(at, src.Length) - 1) + 1;
            return new BladeException(message, LineOf(at), at - lineStart + 1);
        }
    }

#if !DOTBLAZE_RUNTIME
    /// <summary>
    /// MSBuild task: translate each .blade.html file into a .cshtml under <see cref="OutputDirectory"/>. Each output item
    /// keeps its Blade source path as Link metadata; shared imports use the compiler's reserved import path.
    /// </summary>
    public class DotBlazeCompileBlade : Microsoft.Build.Utilities.Task
    {
        [Microsoft.Build.Framework.Required] public Microsoft.Build.Framework.ITaskItem[] Sources { get; set; } = new Microsoft.Build.Framework.ITaskItem[0];
        [Microsoft.Build.Framework.Required] public string ProjectDirectory { get; set; } = "";
        [Microsoft.Build.Framework.Required] public string OutputDirectory { get; set; } = "";
        /// <summary>The project's root namespace; single file live components go in {RootNamespace}.LiveComponents.</summary>
        public string RootNamespace { get; set; } = "";
        [Microsoft.Build.Framework.Output] public Microsoft.Build.Framework.ITaskItem[] Generated { get; set; } = new Microsoft.Build.Framework.ITaskItem[0];
        /// <summary>The C# classes of single file live components, to compile with the project.</summary>
        [Microsoft.Build.Framework.Output] public Microsoft.Build.Framework.ITaskItem[] GeneratedCode { get; set; } = new Microsoft.Build.Framework.ITaskItem[0];

        public override bool Execute()
        {
            var output = Path.GetFullPath(Path.Combine(ProjectDirectory, OutputDirectory));
            var generated = new List<Microsoft.Build.Framework.ITaskItem>();
            var code = new List<Microsoft.Build.Framework.ITaskItem>();
            var written = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            // Folders whose _ViewImports adds DotBlaze's tag helpers; it applies to every view below.
            var componentFolders = new List<string>();
            foreach (var imports in ImportFiles())
                if (BladeCompiler.AddsComponentTags(File.ReadAllText(imports)))
                    componentFolders.Add(Path.GetDirectoryName(Path.GetFullPath(imports))!.TrimEnd('/', '\\') + Path.DirectorySeparatorChar);

            foreach (var source in Sources)
            {
                var full = source.GetMetadata("FullPath");
                var relative = Relative(full).Replace('\\', '/');
                var target = relative.Substring(0, relative.Length - ".blade.html".Length) + ".cshtml";
                if (File.Exists(Path.Combine(ProjectDirectory, target)))
                {
                    Log.LogError(null, "BLADE002", null, full, 0, 0, 0, 0, $"Both {relative} and {target} exist; keep one of them.");
                    continue;
                }

                string razor;
                string? csharp;
                try
                {
                    var split = BladeCompiler.SplitLiveComponent(File.ReadAllText(full), relative, RootNamespace, full);
                    csharp = split.CSharp;
                    razor = BladeCompiler.Compile(split.Blade, relative, componentFolders.Exists(f => Path.GetFullPath(full).StartsWith(f, StringComparison.OrdinalIgnoreCase)));
                }
                catch (BladeException e)
                {
                    Log.LogError(null, e.Code, null, full, e.Line, e.Column, 0, 0, e.Message);
                    continue;
                }

                var path = Path.Combine(output, target.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                Write(path, razor);
                written.Add(path);
                if (csharp != null)
                {
                    var classPath = path.Substring(0, path.Length - ".cshtml".Length) + ".blade.g.cs";
                    Write(classPath, csharp);
                    written.Add(classPath);
                    code.Add(new Microsoft.Build.Utilities.TaskItem(classPath));
                }

                var item = new Microsoft.Build.Utilities.TaskItem(path);
                item.SetMetadata("Link", (Path.GetFileName(relative) == "_ViewImports.blade.html" ? target : relative).Replace('/', Path.DirectorySeparatorChar));
                generated.Add(item);
            }

            // Remove views whose .blade.html file was deleted.
            if (Directory.Exists(output))
                foreach (var pattern in new[] { "*.cshtml", "*.blade.g.cs" })
                    foreach (var stale in Directory.GetFiles(output, pattern, SearchOption.AllDirectories))
                        if (!written.Contains(stale)) File.Delete(stale);

            Generated = generated.ToArray();
            GeneratedCode = code.ToArray();
            return !Log.HasLoggedErrors;
        }

        // _ViewImports.blade.html among the sources, and _ViewImports.cshtml in the folders above them.
        IEnumerable<string> ImportFiles()
        {
            var root = Path.GetFullPath(ProjectDirectory).TrimEnd('/', '\\');
            var folders = new HashSet<string>(StringComparer.Ordinal);
            foreach (var source in Sources)
            {
                var full = Path.GetFullPath(source.GetMetadata("FullPath"));
                if (Path.GetFileName(full) == "_ViewImports.blade.html") yield return full;
                for (var folder = Path.GetDirectoryName(full); folder != null && folder.StartsWith(root, StringComparison.OrdinalIgnoreCase) && folders.Add(folder); folder = Path.GetDirectoryName(folder))
                    if (File.Exists(Path.Combine(folder, "_ViewImports.cshtml"))) yield return Path.Combine(folder, "_ViewImports.cshtml");
            }
        }

        // Only rewrite changed files, so incremental builds stay incremental.
        static void Write(string path, string content)
        {
            if (!File.Exists(path) || File.ReadAllText(path) != content) File.WriteAllText(path, content);
        }

        string Relative(string full)
        {
            var root = Path.GetFullPath(ProjectDirectory).TrimEnd('/', '\\') + Path.DirectorySeparatorChar;
            return full.StartsWith(root, StringComparison.OrdinalIgnoreCase) ? full.Substring(root.Length) : Path.GetFileName(full);
        }
    }
#endif
}
