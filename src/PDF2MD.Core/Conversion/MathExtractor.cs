using System.Text;
using System.Text.RegularExpressions;
using UglyToad.PdfPig.Content;

namespace PDF2MD.Core.Conversion;

public static partial class MathExtractor
{
    private static readonly Dictionary<char, string> SymbolMap = new()
    {
        ['α'] = @"\alpha", ['β'] = @"\beta", ['γ'] = @"\gamma", ['δ'] = @"\delta",
        ['ε'] = @"\varepsilon", ['ϵ'] = @"\epsilon", ['ζ'] = @"\zeta", ['η'] = @"\eta",
        ['θ'] = @"\theta", ['ϑ'] = @"\vartheta", ['ι'] = @"\iota", ['κ'] = @"\kappa",
        ['λ'] = @"\lambda", ['μ'] = @"\mu", ['ν'] = @"\nu", ['ξ'] = @"\xi",
        ['π'] = @"\pi", ['ρ'] = @"\rho", ['σ'] = @"\sigma", ['ς'] = @"\varsigma",
        ['τ'] = @"\tau", ['υ'] = @"\upsilon", ['φ'] = @"\varphi", ['ϕ'] = @"\phi",
        ['χ'] = @"\chi", ['ψ'] = @"\psi", ['ω'] = @"\omega",
        ['Γ'] = @"\Gamma", ['Δ'] = @"\Delta", ['Θ'] = @"\Theta", ['Λ'] = @"\Lambda",
        ['Ξ'] = @"\Xi", ['Π'] = @"\Pi", ['Σ'] = @"\Sigma", ['Φ'] = @"\Phi",
        ['Ψ'] = @"\Psi", ['Ω'] = @"\Omega",
        ['±'] = @"\pm", ['∓'] = @"\mp", ['×'] = @"\times", ['÷'] = @"\div",
        ['·'] = @"\cdot", ['≤'] = @"\leq", ['≥'] = @"\geq", ['≠'] = @"\neq",
        ['≈'] = @"\approx", ['≡'] = @"\equiv", ['∼'] = @"\sim", ['∞'] = @"\infty",
        ['∑'] = @"\sum", ['∏'] = @"\prod", ['∫'] = @"\int", ['√'] = @"\sqrt",
        ['∂'] = @"\partial", ['∇'] = @"\nabla", ['∈'] = @"\in", ['∉'] = @"\notin",
        ['⊂'] = @"\subset", ['⊆'] = @"\subseteq", ['∪'] = @"\cup", ['∩'] = @"\cap",
        ['→'] = @"\to", ['←'] = @"\leftarrow", ['↔'] = @"\leftrightarrow",
        ['⇒'] = @"\Rightarrow", ['⇔'] = @"\Leftrightarrow", ['∀'] = @"\forall",
        ['∃'] = @"\exists", ['¬'] = @"\neg", ['∧'] = @"\land", ['∨'] = @"\lor",
        ['−'] = "-"
    };

    private static readonly string[] MathFontTokens =
    [
        "CMMI", "CMSY", "CMEX", "CMR10", "CAMBRIAMATH", "CAMBRIA MATH",
        "STIX", "SYMBOL", "MT EXTRA", "EUCLID", "LATINMODERNMATH", "LMMATH",
        "ASANA-MATH", "XITS", "MSAM", "MSBM", "MATH"
    ];

    [GeneratedRegex(@"^\s*(.+?)\s*\((\d+(?:\.\d+)?)\)\s*$")]
    private static partial Regex EquationTagRegex();

    [GeneratedRegex(@"(\d),(\d)")]
    private static partial Regex DecimalCommaRegex();

    [GeneratedRegex(@"(?<!\\)\$")]
    private static partial Regex UnescapedDollarRegex();

    public static bool IsMathFont(string? fontName)
    {
        if (string.IsNullOrWhiteSpace(fontName)) return false;
        var upper = fontName.ToUpperInvariant();
        foreach (var token in MathFontTokens)
        {
            if (upper.Contains(token, StringComparison.Ordinal))
                return true;
        }
        return false;
    }

    public static bool IsMathSymbol(char c) => SymbolMap.ContainsKey(c);

    public static bool IsDisplayFormulaLine(IReadOnlyList<Letter> lineLetters, double pageWidth)
    {
        if (lineLetters.Count == 0) return false;
        var text = string.Concat(lineLetters.Select(l => l.Value)).Trim();
        if (text.Length < 3) return false;

        // Reject dot leaders (table of contents)
        if (text.Contains("....") || text.Contains(". . .")) return false;

        int mathCount = 0;
        int operatorCount = 0;
        foreach (var l in lineLetters)
        {
            if (IsMathFont(l.FontName)) mathCount++;
            if (l.Value.Length == 1 && (IsMathSymbol(l.Value[0]) || "=+-*/<>^_∑∫√".Contains(l.Value[0])))
                operatorCount++;
        }

        double mathRatio = (double)mathCount / lineLetters.Count;
        double left = lineLetters.Min(l => l.GlyphRectangle.Left);
        double right = lineLetters.Max(l => l.GlyphRectangle.Right);
        bool roughlyCentered = left > pageWidth * 0.14 && (pageWidth - right) > pageWidth * 0.10;

        return (mathRatio >= 0.35 && operatorCount >= 1) ||
               (roughlyCentered && operatorCount >= 2 && text.Length <= 120 && !text.EndsWith('.'));
    }

    public static string ConvertDisplayLineToLatex(IReadOnlyList<Letter> letters, double bodyFontSize)
    {
        var raw = ReconstructFromLetters(letters, bodyFontSize);
        raw = DecimalCommaRegex().Replace(raw, "$1{,}$2");

        var tagMatch = EquationTagRegex().Match(raw);
        if (tagMatch.Success && tagMatch.Groups[1].Value.Length >= 2)
        {
            var expr = tagMatch.Groups[1].Value.Trim();
            var num = tagMatch.Groups[2].Value;
            return $"{expr} \\tag{{{num}}}";
        }
        return raw.Trim();
    }

    public static string ReconstructFromLetters(IReadOnlyList<Letter> letters, double baseFontSize)
    {
        if (letters.Count == 0) return string.Empty;
        var ordered = letters.OrderBy(l => l.GlyphRectangle.Left).ToList();
        double medianBottom = ordered.Select(l => l.GlyphRectangle.Bottom).OrderBy(v => v).ElementAt(ordered.Count / 2);

        var sb = new StringBuilder();
        double prevRight = ordered[0].GlyphRectangle.Left;

        for (int i = 0; i < ordered.Count; i++)
        {
            var l = ordered[i];
            if (i > 0 && l.GlyphRectangle.Left - prevRight > baseFontSize * 0.22)
                sb.Append(' ');

            var token = MapToken(l.Value);
            bool isSmall = l.PointSize > 0 && l.PointSize < baseFontSize * 0.80;
            double yDiff = l.GlyphRectangle.Bottom - medianBottom;

            if (isSmall && yDiff > baseFontSize * 0.20)
            {
                sb.Append($"^{{{token}}}");
            }
            else if (isSmall && yDiff < -baseFontSize * 0.12)
            {
                sb.Append($"_{{{token}}}");
            }
            else
            {
                sb.Append(token);
            }

            prevRight = Math.Max(prevRight, l.GlyphRectangle.Right);
        }

        // Merge consecutive superscripts/subscripts like ^{2}^{3} -> ^{23}
        var result = sb.ToString();
        result = Regex.Replace(result, @"\^\{([^}]+)\}\^\{([^}]+)\}", "^{$1$2}");
        result = Regex.Replace(result, @"_\{([^}]+)\}_\{([^}]+)\}", "_{$1$2}");
        result = Regex.Replace(result, @"\s{2,}", " ");
        return result.Trim();
    }

    /// <summary>
    /// Converts isolated Greek letters / math symbols in prose to inline $...$ and escapes literal $.
    /// </summary>
    public static string ProcessInlineMathAndEscapeDollars(string text)
    {
        if (string.IsNullOrEmpty(text)) return text;

        // First escape literal currency $ (e.g. $24.95 -> \$24.95)
        var escaped = UnescapedDollarRegex().Replace(text, @"\$");

        // Wrap standalone Greek/math symbol sequences (e.g. α ≥ 0,70) in $...$
        var sb = new StringBuilder(escaped.Length);
        int i = 0;
        while (i < escaped.Length)
        {
            if (SymbolMap.ContainsKey(escaped[i]))
            {
                int start = i;
                int end = i;
                while (end < escaped.Length && (SymbolMap.ContainsKey(escaped[end]) ||
                       char.IsDigit(escaped[end]) || " ,.=+-/()<>^_".Contains(escaped[end])))
                {
                    end++;
                }

                // Trim trailing prose punctuation/spaces strictly on the INPUT slice [start..end]
                while (end > start + 1 && (escaped[end - 1] == ' ' || escaped[end - 1] == '.' || escaped[end - 1] == ',' || escaped[end - 1] == ')'))
                {
                    if (escaped[end - 1] == ')' && escaped[start..end].Contains('(')) break;
                    end--;
                }

                var mathSb = new StringBuilder();
                for (int k = start; k < end; k++)
                {
                    if (SymbolMap.TryGetValue(escaped[k], out var tex))
                    {
                        if (mathSb.Length > 0 && char.IsLetterOrDigit(mathSb[^1]))
                            mathSb.Append(' ');
                        mathSb.Append(tex);
                        if (k + 1 < end && char.IsLetterOrDigit(escaped[k + 1]))
                            mathSb.Append(' ');
                    }
                    else
                    {
                        mathSb.Append(escaped[k]);
                    }
                }

                var run = DecimalCommaRegex().Replace(mathSb.ToString().Trim(), "$1{,}$2");
                if (!string.IsNullOrWhiteSpace(run))
                    sb.Append('$').Append(run).Append('$');
                else
                    sb.Append(escaped[start..end]);

                // Always advance strictly past start
                i = Math.Max(end, start + 1);
            }
            else
            {
                sb.Append(escaped[i]);
                i++;
            }
        }

        return sb.ToString();
    }

    private static string MapToken(string val)
    {
        if (string.IsNullOrEmpty(val)) return string.Empty;
        if (val.Length == 1 && SymbolMap.TryGetValue(val[0], out var tex))
            return tex;
        var sb = new StringBuilder();
        foreach (var ch in val)
        {
            if (SymbolMap.TryGetValue(ch, out var t))
                sb.Append(t).Append(' ');
            else
                sb.Append(ch);
        }
        return sb.ToString().TrimEnd();
    }
}
