using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace NuGetDesktop.Markdown;

internal static class DiagramColors
{
    private static readonly Regex Declaration = new(@"(--[\w-]+)\s*:\s*([^;]+?)\s*(?:;|$)", RegexOptions.Compiled);
    private static readonly Regex SvgBlock = new(@"\bsvg\s*\{([^}]*)\}", RegexOptions.Compiled);
    private static readonly Regex RootStyleAttr = new(@"^<svg\b[^>]*\bstyle=""([^""]*)""", RegexOptions.Compiled);
    private static readonly Regex StyleTag = new(@"<style>.*?</style>", RegexOptions.Singleline | RegexOptions.Compiled);
    private static readonly Regex FontRules = new(@"(?m)^\s*(text|\.mono)\s*\{[^}]*\}", RegexOptions.Compiled);
    private static readonly Regex VarOrMixAttr = new(@"(\s[\w:-]+="")([^""]*(?:var\(|color-mix\()[^""]*)""", RegexOptions.Compiled);
    private static readonly Regex StripRootStyle = new(@"^(<svg\b[^>]*?)\s+style=""[^""]*""", RegexOptions.Compiled);
    private static readonly Regex ColorMixWeight = new(@"^(.*?)\s+([\d.]+)%$", RegexOptions.Compiled);
    private static readonly Regex RemSize = new(@"^([\d.]+)rem$", RegexOptions.Compiled);
    private static readonly Regex RgbColor = new(@"^rgba?\(\s*([\d.]+)[\s,]+([\d.]+)[\s,]+([\d.]+)(?:[\s,/]+([\d.]+))?\s*\)$", RegexOptions.Compiled);

    /// <summary>
    /// Replaces CSS variables and color-mix() with fixed colors and removes shadows and rules that Typst's SVG does not
    /// understand. The result looks the same on a white background.
    /// </summary>
    public static string Flatten(string svg)
    {
        var vars = new Dictionary<string, string>(StringComparer.Ordinal);
        // first those of the root element (style="--bg:…"), then the derived ones of the sheet's "svg { … }" block
        var root = RootStyleAttr.Match(svg);
        if (root.Success) foreach (Match d in Declaration.Matches(root.Groups[1].Value)) vars[d.Groups[1].Value] = d.Groups[2].Value;
        var leaf = SvgBlock.Match(svg);
        if (leaf.Success) foreach (Match d in Declaration.Matches(leaf.Groups[1].Value)) vars.TryAdd(d.Groups[1].Value, d.Groups[2].Value);

        var evaluator = new Evaluator(vars);

        // the style sheet: only the font; variables and shadows out
        var result = StyleTag.Replace(svg, m =>
        {
            var matches = FontRules.Matches(m.Value);
            if (matches.Count == 0) return "<style>\n  \n</style>";
            var sb = new StringBuilder("<style>\n  ");
            for (int i = 0; i < matches.Count; i++)
            {
                if (i > 0) sb.Append("\n  ");
                sb.Append(matches[i].Value.AsSpan().Trim());
            }
            sb.Append("\n</style>");
            return sb.ToString();
        });
        // attributes with var( or color-mix(
        result = VarOrMixAttr.Replace(result, m => m.Groups[1].Value + evaluator.Evaluate(m.Groups[2].Value) + "\"");
        // the root's style is no longer needed
        result = StripRootStyle.Replace(result, "$1");
        return result;
    }

    /// <summary>Evaluates var(--x, fallback), color-mix(in srgb, A n%, B) and rem sizes to px.</summary>
    private sealed class Evaluator(Dictionary<string, string> vars)
    {
        private readonly Dictionary<string, string> _cache = new(StringComparer.Ordinal);
        private int _depth;

        public string Evaluate(string expr)
        {
            if (_cache.TryGetValue(expr, out var cached)) return cached;
            if (++_depth > 40) return expr;
            try
            {
                string evaluated;
                if (!expr.Contains("var(", StringComparison.Ordinal) && !expr.Contains("color-mix(", StringComparison.Ordinal))
                {
                    evaluated = Rem(expr.Trim());
                }
                else
                {
                    var s = new StringBuilder(expr.Length);
                    var i = 0;
                    while (i < expr.Length)
                    {
                        if (Starts(expr, i, "var(") || Starts(expr, i, "color-mix("))
                        {
                            var opens = expr.IndexOf('(', i);
                            var closing = ClosingParen(expr, opens);
                            var inside = expr[(opens + 1)..closing];
                            s.Append(Starts(expr, i, "var(") ? Variable(inside) : ColorMix(inside));
                            i = closing + 1;
                        }
                        else s.Append(expr[i++]);
                    }
                    evaluated = Rem(s.ToString().Trim());
                }
                if (_depth <= 10) _cache[expr] = evaluated;
                return evaluated;
            }
            finally { _depth--; }
        }

        private static bool Starts(string s, int i, string t) => string.CompareOrdinal(s, i, t, 0, t.Length) == 0;

        private static int ClosingParen(string s, int opens)
        {
            var level = 0;
            for (var j = opens; j < s.Length; j++)
            {
                if (s[j] == '(') level++;
                else if (s[j] == ')' && --level == 0) return j;
            }
            return s.Length - 1;
        }

        /// <summary>Parts separated by top-level commas.</summary>
        private static List<string> Parts(string s)
        {
            var parts = new List<string>(3);
            var level = 0;
            var from = 0;
            for (var j = 0; j < s.Length; j++)
            {
                if (s[j] == '(') level++;
                else if (s[j] == ')') level--;
                else if (s[j] == ',' && level == 0) { parts.Add(s[from..j].Trim()); from = j + 1; }
            }
            parts.Add(s[from..].Trim());
            return parts;
        }

        private string Variable(string inside)
        {
            var parts = Parts(inside);
            var name = parts[0];
            if (vars.TryGetValue(name, out var v)) return Evaluate(v);
            return parts.Count > 1 ? Evaluate(string.Join(", ", parts.Skip(1))) : "#000000";
        }

        private string ColorMix(string inside)
        {
            var parts = Parts(inside);
            if (parts.Count < 3) return "#000000";
            (Rgba Color, double? Weight) Read(string p)
            {
                var m = ColorMixWeight.Match(p);
                var color = Evaluate(m.Success ? m.Groups[1].Value : p);
                return (Rgba.Read(color), m.Success ? double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture) / 100 : null);
            }
            var (a, pa) = Read(parts[1]);
            var (b, pb) = Read(parts[2]);
            var wa = pa ?? (pb is { } x ? 1 - x : 0.5);
            return Rgba.Mix(a, b, wa).Css();
        }

        private static string Rem(string value)
        {
            if (!value.EndsWith("rem", StringComparison.Ordinal)) return value;
            return RemSize.Replace(value, static m =>
                (double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) * 16).ToString("0.##", CultureInfo.InvariantCulture) + "px");
        }
    }

    private readonly record struct Rgba(double R, double G, double B, double A)
    {
        public static Rgba Read(string c)
        {
            var span = c.AsSpan().Trim();
            if (span.Equals("transparent", StringComparison.OrdinalIgnoreCase)) return new(0, 0, 0, 0);
            if (span.StartsWith("#"))
            {
                static int Byte(ReadOnlySpan<char> hex, int i) => int.Parse(hex.Slice(i, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                var h = span[1..];
                if (h.Length is 3 or 4)
                {
                    Span<char> expanded = stackalloc char[8];
                    for (int i = 0; i < h.Length; i++)
                        expanded[i * 2] = expanded[i * 2 + 1] = h[i];
                    var full = expanded[..(h.Length * 2)];
                    return new(Byte(full, 0), Byte(full, 2), Byte(full, 4), full.Length == 8 ? Byte(full, 6) / 255.0 : 1);
                }
                if (h.Length >= 6)
                    return new(Byte(h, 0), Byte(h, 2), Byte(h, 4), h.Length == 8 ? Byte(h, 6) / 255.0 : 1);
            }
            var trimmed = span.Length == c.Length ? c : span.ToString();
            var rgb = RgbColor.Match(trimmed);
            if (rgb.Success)
            {
                double N(int g) => double.Parse(rgb.Groups[g].Value, CultureInfo.InvariantCulture);
                return new(N(1), N(2), N(3), rgb.Groups[4].Success ? N(4) : 1);
            }
            if (span.Equals("white", StringComparison.OrdinalIgnoreCase)) return new(255, 255, 255, 1);
            if (span.Equals("none", StringComparison.OrdinalIgnoreCase)) return new(0, 0, 0, 0);
            return new(0, 0, 0, 1);
        }

        /// <summary>color-mix in sRGB with premultiplied alpha, as CSS does.</summary>
        public static Rgba Mix(Rgba a, Rgba b, double wa)
        {
            var wb = 1 - wa;
            var alpha = a.A * wa + b.A * wb;
            if (alpha <= 0) return new(0, 0, 0, 0);
            double C(double x, double y) => (x * a.A * wa + y * b.A * wb) / alpha;
            return new(C(a.R, b.R), C(a.G, b.G), C(a.B, b.B), alpha);
        }

        public string Css()
        {
            static int N(double x) => (int)Math.Round(Math.Clamp(x, 0, 255));
            return A >= 0.999
                ? $"#{N(R):X2}{N(G):X2}{N(B):X2}"
                : $"rgba({N(R)},{N(G)},{N(B)},{A.ToString("0.###", CultureInfo.InvariantCulture)})";
        }
    }
}
