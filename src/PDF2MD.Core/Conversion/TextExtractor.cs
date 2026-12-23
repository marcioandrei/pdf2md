using System.Text;
using System.Text.RegularExpressions;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;

namespace PDF2MD.Core.Conversion;

public sealed class VisualLine
{
    public List<Letter> Letters { get; } = new();
    public double BaselineY { get; set; }
    public double Left { get; set; }
    public double Right { get; set; }
    public double Top { get; set; }
    public double Bottom { get; set; }
    public double AvgFontSize { get; set; }
    public bool IsBold { get; set; }
    public bool IsItalic { get; set; }
    public bool IsMonospace { get; set; }
    public string PlainText { get; set; } = string.Empty;
}

public static partial class TextExtractor
{
    // Portuguese enclitics and common hyphenated compounds to keep hyphenated
    private static readonly Regex EncliticRegex = new(
        @"-(lo|la|los|las|se|me|te|nos|vos|lhe|lhes|no|na|nos|nas)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    [GeneratedRegex(@"^(?:[ivxlcdm]+|\d+)$", RegexOptions.IgnoreCase)]
    private static partial Regex StandalonePageNumberRegex();

    [GeneratedRegex(@"^(\d+(?:\.\d+)*)\s+(.+)$")]
    private static partial Regex NumberedHeadingRegex();

    [GeneratedRegex(@"^([•\-\*–—▪◦●])\s+(.+)$")]
    private static partial Regex BulletListRegex();

    [GeneratedRegex(@"^(\d+[\.\)])\s+(.+)$")]
    private static partial Regex OrderedListRegex();

    [GeneratedRegex(@"^(.+?)\s*\.{3,}\s*(\d+|[ivxlcdm]+)$", RegexOptions.IgnoreCase)]
    private static partial Regex TocLineRegex();

    public static double ComputeBodyFontSize(PdfDocument doc)
    {
        var buckets = new Dictionary<int, int>();
        int maxPages = Math.Min(doc.NumberOfPages, 25);
        for (int p = 1; p <= maxPages; p++)
        {
            Page page;
            try { page = doc.GetPage(p); } catch { continue; }
            foreach (var l in page.Letters)
            {
                if (char.IsWhiteSpace(l.Value.FirstOrDefault())) continue;
                int sz = (int)Math.Round(l.PointSize * 2); // half-point resolution
                if (sz <= 0) continue;
                buckets[sz] = buckets.GetValueOrDefault(sz) + 1;
            }
        }
        if (buckets.Count == 0) return 11.0;
        return buckets.OrderByDescending(kv => kv.Value).First().Key / 2.0;
    }

    public static (HashSet<string> RepeatedHeadersFooters, Dictionary<int, string> PrintedPageNumbers)
        AnalyzeHeadersFootersAndPageNumbers(PdfDocument doc)
    {
        var topBottomFreq = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var printedNumbers = new Dictionary<int, string>();
        int totalPages = doc.NumberOfPages;

        for (int p = 1; p <= totalPages; p++)
        {
            Page page;
            try { page = doc.GetPage(p); } catch { continue; }
            var lines = BuildVisualLines(page.Letters, page.Width, excludedRegions: null);
            if (lines.Count == 0) continue;

            var topLines = lines.Take(2).ToList();
            var bottomLines = lines.TakeLast(2).ToList();

            foreach (var l in topLines.Concat(bottomLines))
            {
                var t = l.PlainText.Trim();
                if (string.IsNullOrWhiteSpace(t)) continue;

                // Check standalone printed page number
                if (!printedNumbers.ContainsKey(p) && StandalonePageNumberRegex().IsMatch(t) && t.Length <= 6)
                {
                    printedNumbers[p] = t;
                }
                else
                {
                    // Normalize digits for repeating header/footer detection
                    var norm = Regex.Replace(t, @"\d+", "#");
                    if (norm.Length <= 120)
                        topBottomFreq[norm] = topBottomFreq.GetValueOrDefault(norm) + 1;
                }
            }
        }

        int threshold = totalPages >= 4 ? Math.Max(3, (int)(totalPages * 0.35)) : int.MaxValue;
        var repeated = topBottomFreq
            .Where(kv => kv.Value >= threshold)
            .Select(kv => kv.Key)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        return (repeated, printedNumbers);
    }

    public static List<VisualLine> BuildVisualLines(
        IReadOnlyList<Letter> letters,
        double pageWidth,
        IReadOnlyList<PdfRectangle>? excludedRegions)
    {
        var filtered = excludedRegions == null || excludedRegions.Count == 0
            ? letters.ToList()
            : letters.Where(l => !excludedRegions.Any(r => TableExtractor.Intersects(l.GlyphRectangle, r))).ToList();

        if (filtered.Count == 0) return new List<VisualLine>();

        // Detect 2-column layout
        var columns = SplitIntoColumnsIfTwoColumn(filtered, pageWidth);
        var allLines = new List<VisualLine>();

        foreach (var colLetters in columns)
        {
            var colLines = ClusterLettersIntoLines(colLetters);
            allLines.AddRange(colLines);
        }

        return allLines;
    }

    private static List<List<Letter>> SplitIntoColumnsIfTwoColumn(List<Letter> letters, double pageWidth)
    {
        double mid = pageWidth / 2.0;
        double gutterHalf = pageWidth * 0.025;

        int leftCount = 0, rightCount = 0, crossingCount = 0;
        foreach (var l in letters)
        {
            if (string.IsNullOrWhiteSpace(l.Value)) continue;
            if (l.GlyphRectangle.Right < mid - gutterHalf) leftCount++;
            else if (l.GlyphRectangle.Left > mid + gutterHalf) rightCount++;
            else crossingCount++;
        }

        int total = leftCount + rightCount + crossingCount;
        bool isTwoCol = total >= 120 &&
                        leftCount >= total * 0.25 &&
                        rightCount >= total * 0.25 &&
                        crossingCount < total * 0.06;

        if (!isTwoCol)
            return new List<List<Letter>> { letters };

        // Separate full-width header/title lines above the 2-column body
        var leftLetters = new List<Letter>();
        var rightLetters = new List<Letter>();
        foreach (var l in letters)
        {
            double cx = (l.GlyphRectangle.Left + l.GlyphRectangle.Right) / 2.0;
            if (cx <= mid) leftLetters.Add(l);
            else rightLetters.Add(l);
        }

        return new List<List<Letter>> { leftLetters, rightLetters };
    }

    private static List<VisualLine> ClusterLettersIntoLines(List<Letter> letters)
    {
        var sorted = letters
            .OrderByDescending(l => Math.Round(l.StartBaseLine.Y / 2.5))
            .ThenBy(l => l.GlyphRectangle.Left)
            .ToList();

        var lines = new List<VisualLine>();
        foreach (var l in sorted)
        {
            var target = lines.FirstOrDefault(ln => Math.Abs(ln.BaselineY - l.StartBaseLine.Y) <= Math.Max(3.0, ln.AvgFontSize * 0.35));
            if (target == null)
            {
                target = new VisualLine { BaselineY = l.StartBaseLine.Y, AvgFontSize = l.PointSize > 0 ? l.PointSize : 10 };
                lines.Add(target);
            }
            target.Letters.Add(l);
        }

        foreach (var ln in lines)
        {
            ln.Letters.Sort((a, b) => a.GlyphRectangle.Left.CompareTo(b.GlyphRectangle.Left));
            ln.Left = ln.Letters.Min(l => l.GlyphRectangle.Left);
            ln.Right = ln.Letters.Max(l => l.GlyphRectangle.Right);
            ln.Top = ln.Letters.Max(l => l.GlyphRectangle.Top);
            ln.Bottom = ln.Letters.Min(l => l.GlyphRectangle.Bottom);
            var sized = ln.Letters.Where(l => l.PointSize > 0 && !string.IsNullOrWhiteSpace(l.Value)).ToList();
            ln.AvgFontSize = sized.Count > 0 ? sized.Average(l => l.PointSize) : 10.0;
            ln.PlainText = ReconstructLineText(ln.Letters, ln.AvgFontSize, detailedFormatting: false, links: null, bodySize: ln.AvgFontSize);

            int nonSpace = Math.Max(1, sized.Count);
            ln.IsBold = sized.Count(l => IsBoldFont(l.FontName)) >= nonSpace * 0.7;
            ln.IsItalic = sized.Count(l => IsItalicFont(l.FontName)) >= nonSpace * 0.7;
            ln.IsMonospace = sized.Count(l => IsMonoFont(l.FontName)) >= nonSpace * 0.7;
        }

        return lines.OrderByDescending(l => l.BaselineY).ToList();
    }

    public static string ReconstructLineText(
        IReadOnlyList<Letter> letters,
        double lineFontSize,
        bool detailedFormatting,
        IReadOnlyList<ExtractedHyperlink>? links,
        double bodySize)
    {
        if (letters.Count == 0) return string.Empty;

        var sb = new StringBuilder();
        double minWordGap = Math.Max(1.0, lineFontSize * 0.15);
        double prevRight = letters[0].GlyphRectangle.Left;

        // Build styled spans
        var runs = new List<(string Text, bool Bold, bool Italic, bool Mono, bool Sup, bool Sub, string? Link)>();
        double medianBaseline = letters.Select(l => l.StartBaseLine.Y).OrderBy(v => v).ElementAt(letters.Count / 2);

        for (int i = 0; i < letters.Count; i++)
        {
            var l = letters[i];
            if (i > 0)
            {
                double gap = l.GlyphRectangle.Left - prevRight;
                if (gap > minWordGap && !string.IsNullOrWhiteSpace(l.Value))
                {
                    if (runs.Count == 0 || !runs[^1].Text.EndsWith(' '))
                        AppendRun(runs, " ", false, false, false, false, false, null);
                }
            }

            bool bold = detailedFormatting && IsBoldFont(l.FontName);
            bool italic = detailedFormatting && IsItalicFont(l.FontName);
            bool mono = detailedFormatting && IsMonoFont(l.FontName);

            bool small = l.PointSize > 0 && l.PointSize < lineFontSize * 0.78;
            double dy = l.StartBaseLine.Y - medianBaseline;
            bool sup = small && dy > lineFontSize * 0.22;
            bool sub = small && dy < -lineFontSize * 0.14;

            string? uri = null;
            if (detailedFormatting && links != null && links.Count > 0)
            {
                uri = links.FirstOrDefault(lk => TableExtractor.Intersects(l.GlyphRectangle, lk.Bounds))?.Uri;
            }

            AppendRun(runs, l.Value, bold, italic, mono, sup, sub, uri);
            prevRight = Math.Max(prevRight, l.GlyphRectangle.Right);
        }

        foreach (var r in runs)
        {
            var t = r.Text;
            if (string.IsNullOrWhiteSpace(t))
            {
                sb.Append(t);
                continue;
            }

            // Pull leading/trailing whitespace outside emphasis markers
            var lead = t[..(t.Length - t.TrimStart().Length)];
            var trail = t[(t.TrimEnd().Length)..];
            var core = t.Trim();

            if (r.Sup)
                core = detailedFormatting ? $"<sup>{core}</sup>" : ToUnicodeSuperscript(core);
            else if (r.Sub)
                core = detailedFormatting ? $"<sub>{core}</sub>" : ToUnicodeSubscript(core);
            else if (r.Mono && !core.Contains('`'))
                core = $"`{core}`";
            else if (r.Bold && r.Italic)
                core = $"***{core}***";
            else if (r.Bold)
                core = $"**{core}**";
            else if (r.Italic)
                core = $"*{core}*";

            if (!string.IsNullOrEmpty(r.Link))
                core = $"[{core}]({r.Link})";

            sb.Append(lead).Append(core).Append(trail);
        }

        return Regex.Replace(sb.ToString(), @"[ \t]{2,}", " ").Trim();
    }

    private static void AppendRun(
        List<(string Text, bool Bold, bool Italic, bool Mono, bool Sup, bool Sub, string? Link)> runs,
        string text, bool bold, bool italic, bool mono, bool sup, bool sub, string? link)
    {
        if (runs.Count > 0)
        {
            var last = runs[^1];
            if (last.Bold == bold && last.Italic == italic && last.Mono == mono &&
                last.Sup == sup && last.Sub == sub && last.Link == link)
            {
                runs[^1] = (last.Text + text, bold, italic, mono, sup, sub, link);
                return;
            }
        }
        runs.Add((text, bold, italic, mono, sup, sub, link));
    }

    public static bool IsRepeatedHeaderOrFooter(string plainText, HashSet<string> repeatedSet)
    {
        var t = plainText.Trim();
        if (string.IsNullOrEmpty(t)) return true;
        if (StandalonePageNumberRegex().IsMatch(t) && t.Length <= 6) return true;
        var norm = Regex.Replace(t, @"\d+", "#");
        return repeatedSet.Contains(norm);
    }

    public static int DetectHeadingLevel(VisualLine line, double bodyFontSize)
    {
        var t = line.PlainText.Trim();
        if (string.IsNullOrWhiteSpace(t) || t.Length > 180) return 0;
        if (TocLineRegex().IsMatch(t)) return 0;
        if (t.EndsWith('.') && t.Length > 80) return 0;

        double ratio = line.AvgFontSize / Math.Max(6.0, bodyFontSize);
        if (ratio >= 1.55) return 1;
        if (ratio >= 1.30) return 2;
        if (ratio >= 1.15 && line.IsBold) return 3;

        // Numbered bold heading (e.g. "1 Introdução", "1.1 Objetivos")
        if (line.IsBold && t.Length <= 110)
        {
            var m = NumberedHeadingRegex().Match(t);
            if (m.Success)
            {
                int depth = m.Groups[1].Value.Split('.').Length;
                return Math.Clamp(depth + 1, 2, 4);
            }
        }

        return 0;
    }

    public static bool IsTocLine(string text) => TocLineRegex().IsMatch(text.Trim());

    public static bool TryFormatListLine(string formattedText, out string listItem)
    {
        var bm = BulletListRegex().Match(formattedText.Trim());
        if (bm.Success)
        {
            listItem = $"- {bm.Groups[2].Value.Trim()}";
            return true;
        }
        var om = OrderedListRegex().Match(formattedText.Trim());
        if (om.Success)
        {
            var num = om.Groups[1].Value.TrimEnd(')') + (om.Groups[1].Value.EndsWith(')') ? "." : "");
            listItem = $"{num} {om.Groups[2].Value.Trim()}";
            return true;
        }
        listItem = string.Empty;
        return false;
    }

    public static string JoinHyphenated(string existing, string nextLine)
    {
        if (string.IsNullOrEmpty(existing)) return nextLine;
        if (existing.EndsWith('-') && nextLine.Length > 0 && char.IsLetter(nextLine[0]))
        {
            var combinedWithHyphen = existing + nextLine;
            // Keep hyphen for Portuguese enclitics (fazê-lo, dá-se, etc.)
            var lastWordIdx = existing.LastIndexOf(' ');
            var tail = lastWordIdx >= 0 ? existing[(lastWordIdx + 1)..] : existing;
            var firstWordNext = nextLine.Split(' ')[0];
            if (EncliticRegex.IsMatch(tail + firstWordNext))
                return combinedWithHyphen;

            return existing[..^1] + nextLine;
        }
        return existing + " " + nextLine;
    }

    private static bool IsBoldFont(string? fontName)
    {
        if (string.IsNullOrWhiteSpace(fontName)) return false;
        var u = fontName.ToUpperInvariant();
        return u.Contains("BOLD") || u.Contains("BLACK") || u.Contains("HEAVY") || u.Contains("DEMI") || u.Contains("CMBX");
    }

    private static bool IsItalicFont(string? fontName)
    {
        if (string.IsNullOrWhiteSpace(fontName)) return false;
        var u = fontName.ToUpperInvariant();
        return u.Contains("ITALIC") || u.Contains("OBLIQUE") || u.Contains("SLANT") || u.Contains("CMTI");
    }

    private static bool IsMonoFont(string? fontName)
    {
        if (string.IsNullOrWhiteSpace(fontName)) return false;
        var u = fontName.ToUpperInvariant();
        return u.Contains("COURIER") || u.Contains("CONSOLAS") || u.Contains("MONO") || u.Contains("CMTT");
    }

    private static string ToUnicodeSuperscript(string s) => s
        .Replace('0', '⁰').Replace('1', '¹').Replace('2', '²').Replace('3', '³')
        .Replace('4', '⁴').Replace('5', '⁵').Replace('6', '⁶').Replace('7', '⁷')
        .Replace('8', '⁸').Replace('9', '⁹').Replace('+', '⁺').Replace('-', '⁻');

    private static string ToUnicodeSubscript(string s) => s
        .Replace('0', '₀').Replace('1', '₁').Replace('2', '₂').Replace('3', '₃')
        .Replace('4', '₄').Replace('5', '₅').Replace('6', '₆').Replace('7', '₇')
        .Replace('8', '₈').Replace('9', '₉').Replace('+', '₊').Replace('-', '₋');
}
