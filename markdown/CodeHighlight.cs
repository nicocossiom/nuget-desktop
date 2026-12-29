using System.Collections.Concurrent;
using System.Text;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using TextMateSharp.Grammars;
using TextMateSharp.Registry;
using TextMateSharp.Themes;
using Style = TextMateSharp.Themes.FontStyle;

namespace NuGetDesktop.Markdown;

internal static class CodeHighlight
{
    const Style AppliedStyleMask = Style.Bold | Style.Italic;
    static readonly Lock Sync = new();
    static readonly RegistryOptions Options = new(ThemeName.DarkPlus);
    static readonly Registry Languages = new(new GrammarCatalog(Options));
    static readonly Dictionary<ThemeName, ThemePalette> Themes = [];
    static readonly Dictionary<string, IGrammar?> GrammarCache = new(StringComparer.Ordinal);
    static readonly ConcurrentDictionary<string, string?> ScopeCache = new(StringComparer.Ordinal);

    static readonly Dictionary<string, string> LanguageIds = BuildLanguageIds();

    static Dictionary<string, string> BuildLanguageIds()
    {
        var ids = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var available = Options.GetAvailableLanguages();
        // Prefer canonical IDs over ambiguous aliases and file extensions.
        foreach (var language in available) ids[language.Id] = language.Id;
        foreach (var language in available)
            foreach (var alias in language.Aliases ?? [])
                ids.TryAdd(alias, language.Id);
        return ids;
    }

    sealed class ScopeNode
    {
        public Dictionary<string, ScopeNode>? Children;
        public bool Resolved;
        public int Foreground;
        public Style FontStyle;
    }

    sealed class ThemePalette
    {
        readonly Theme theme;
        readonly ScopeNode root = new();
        IImmutableSolidColorBrush?[] brushes = new IImmutableSolidColorBrush?[64];
        bool[] resolved = new bool[64];

        public ThemePalette(Theme theme) => this.theme = theme;

        public (int Foreground, Style FontStyle) Match(IList<string> scopes)
        {
            var node = root;
            for (int i = 0; i < scopes.Count; i++)
            {
                var scope = scopes[i];
                var children = node.Children ??= new Dictionary<string, ScopeNode>(4, StringComparer.Ordinal);
                if (!children.TryGetValue(scope, out var next))
                    children[scope] = next = new ScopeNode();
                node = next;
            }
            if (!node.Resolved)
            {
                var rules = theme.Match(scopes);
                int fg = 0;
                Style fs = 0;
                for (int i = 0; i < rules.Count; i++)
                {
                    var rule = rules[i];
                    if (fg == 0 && rule.foreground > 0) fg = rule.foreground;
                    if (fs == 0 && rule.fontStyle > 0) fs = rule.fontStyle;
                    if (fg != 0 && fs != 0) break;
                }
                node.Foreground = fg;
                node.FontStyle = fs & AppliedStyleMask;
                node.Resolved = true;
            }
            return (node.Foreground, node.FontStyle);
        }

        public IImmutableSolidColorBrush? GetBrush(int colorId)
        {
            if (colorId <= 0) return null;
            if (colorId >= resolved.Length)
            {
                int size = Math.Max(colorId + 1, resolved.Length * 2);
                Array.Resize(ref brushes, size);
                Array.Resize(ref resolved, size);
            }
            if (!resolved[colorId])
            {
                resolved[colorId] = true;
                var raw = theme.GetColor(colorId);
                if (raw != null && Color.TryParse(raw, out var ink))
                    brushes[colorId] = new ImmutableSolidColorBrush(ink);
            }
            return brushes[colorId];
        }
    }

    static string? ResolveScope(string fence) => ScopeCache.GetOrAdd(fence, static raw =>
    {
        var name = raw.Trim().ToLowerInvariant();
        if (name.StartsWith("language-", StringComparison.Ordinal))
            name = name["language-".Length..];
        else if (name.StartsWith("lang-", StringComparison.Ordinal))
            name = name["lang-".Length..];

        // Common Markdown spellings missing from the bundled grammar metadata.
        var key = name switch
        {
            "python2" or "python3" or "py2" or "py3" => "python",
            "c-sharp" or "cshar" => "csharp",
            "f-sharp" => "fsharp",
            "node" or "nodejs" or "node.js" => "javascript",
            "shell" or "console" or "shell-session" => "shellscript",
            "pwsh" => "powershell",
            "golang" => "go",
            "nuspec" or "csproj" or "fsproj" or "vbproj" or "msbuild" or "props" or "targets" or "xaml" or "axaml" or "nuget.config" => "xml",
            "appsettings.json" => "jsonc",
            "objc" => "objective-c",
            "vbnet" or "vb.net" => "vb",
            "dotnetcli" or "dotnet" => "shellscript",
            _ => name
        };
        if (GrammarCatalog.Resolve(key) is { } bundled) return bundled;
        return LanguageIds.TryGetValue(key, out var id)
            ? Options.GetScopeByLanguageId(id)
            : Options.GetScopeByExtension("." + key.TrimStart('.'));
    });

    static bool HasUnicodeLineSeparator(string value)
    {
        for (int i = 0; i < value.Length; i++)
            if (value[i] is '\u0085' or '\u2028' or '\u2029') return true;
        return false;
    }

    public static InlineCollection? TryCreateInlines(string code, string? language, ThemeName palette)
    {
        var inlines = new InlineCollection();
        return TryRender(inlines, code, language, palette) ? inlines : null;
    }

    public static bool TryRender(InlineCollection target, string code, string? language, ThemeName palette)
    {
        if (string.IsNullOrWhiteSpace(language) || language.Length > 40 || code.Length > 32000) return false;
        try
        {
            var scope = ResolveScope(language);
            if (scope == null) return false;

            IGrammar? grammar;
            ThemePalette theme;
            lock (Sync)
            {
                if (!GrammarCache.TryGetValue(scope, out grammar))
                    GrammarCache[scope] = grammar = Languages.LoadGrammar(scope);
                if (grammar == null) return false;
                if (!Themes.TryGetValue(palette, out theme!))
                    Themes[palette] = theme = new ThemePalette(Theme.CreateFromRawTheme(Options.LoadTheme(palette), Options));
            }

            if (HasUnicodeLineSeparator(code))
                code = code.ReplaceLineEndings("\n");

            var runs = new List<Run>(Math.Min(256, Math.Max(16, code.Length / 16)));
            var buffer = new StringBuilder(64);
            IImmutableSolidColorBrush? pendingBrush = null;
            int pendingFg = 0;
            Style pendingFs = 0;
            int segmentCount = 0;

            void Flush()
            {
                if (buffer.Length == 0) return;
                var run = new Run(buffer.ToString());
                if (pendingBrush != null)
                    run.Foreground = pendingBrush;
                if (pendingFs != 0)
                {
                    if ((pendingFs & Style.Bold) != 0) run.FontWeight = FontWeight.Bold;
                    if ((pendingFs & Style.Italic) != 0) run.FontStyle = Avalonia.Media.FontStyle.Italic;
                }
                runs.Add(run);
                buffer.Clear();
            }

            static bool IsAsciiWhitespace(ReadOnlySpan<char> slice)
            {
                for (int i = 0; i < slice.Length; i++)
                    if (slice[i] is not (' ' or '\t' or '\n')) return false;
                return true;
            }

            void AppendSegment(ReadOnlySpan<char> slice, int fg, IImmutableSolidColorBrush? brush, Style fs)
            {
                if (buffer.Length > 0 && (fg != pendingFg || fs != pendingFs))
                {
                    // Pure whitespace has no visible foreground glyphs and no background/decorations,
                    // so absorb it into an unstyled-weight preceding run to avoid splitting adjacent runs.
                    if (pendingFs == 0 && IsAsciiWhitespace(slice))
                    {
                        buffer.Append(slice);
                        return;
                    }
                    Flush();
                }
                if (buffer.Length == 0)
                {
                    pendingFg = fg;
                    pendingBrush = brush;
                    pendingFs = fs;
                }
                buffer.Append(slice);
            }

            IStateStack? state = null;
            var elapsed = System.Diagnostics.Stopwatch.StartNew();
            int cursor = 0;
            int length = code.Length;
            lock (Sync)
            {
                while (true)
                {
                    int lineEnd = cursor;
                    while (lineEnd < length && code[lineEnd] is not ('\n' or '\r'))
                        lineEnd++;
                    int lineLength = lineEnd - cursor;
                    var remaining = 500 - elapsed.ElapsedMilliseconds;
                    if (lineLength > 2048 || remaining <= 0) return false;

                    string line = cursor == 0 && lineEnd == length ? code : code.Substring(cursor, lineLength);
                    // Cold grammar initialization can consume most of the block budget on Intel Macs.
                    var budget = cursor == 0 ? remaining : Math.Min(50, remaining);
                    var result = grammar.TokenizeLine(line, state, TimeSpan.FromMilliseconds(budget));
                    state = result.RuleStack;

                    int position = 0;
                    var tokens = result.Tokens;
                    for (int t = 0; t < tokens.Length; t++)
                    {
                        var token = tokens[t];
                        var end = Math.Min(line.Length, token.EndIndex);
                        if (end <= position) continue;
                        if (segmentCount++ >= 4096) return false;
                        var (fg, fs) = theme.Match(token.Scopes);
                        AppendSegment(line.AsSpan(position, end - position), fg, fg > 0 ? theme.GetBrush(fg) : null, fs);
                        position = end;
                    }
                    if (position < line.Length)
                    {
                        if (segmentCount++ >= 4096) return false;
                        AppendSegment(line.AsSpan(position), 0, null, 0);
                    }

                    if (lineEnd >= length) break;
                    if (segmentCount++ >= 4096) return false;
                    AppendSegment("\n", 0, null, 0);
                    cursor = lineEnd + (code[lineEnd] == '\r' && lineEnd + 1 < length && code[lineEnd + 1] == '\n' ? 2 : 1);
                }
            }

            Flush();
            target.AddRange(runs);
            return true;
        }
        catch (Exception)
        {
            // An unsupported grammar should never hide the source.
            target.Clear();
            return false;
        }
    }
}
