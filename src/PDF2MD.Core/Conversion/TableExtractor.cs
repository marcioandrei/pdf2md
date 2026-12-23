using System.Text;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Graphics;

namespace PDF2MD.Core.Conversion;

public sealed class DetectedTable
{
    public PdfRectangle Bounds { get; init; }
    public bool HasRuledLines { get; init; }
    public List<List<string>> Rows { get; init; } = new();
    public List<string> RawLines { get; init; } = new();

    public string ToMarkdownTable()
    {
        if (Rows.Count == 0) return string.Empty;
        int cols = Rows.Max(r => r.Count);
        if (cols < 2) return string.Empty;

        var sb = new StringBuilder();
        for (int r = 0; r < Rows.Count; r++)
        {
            sb.Append('|');
            for (int c = 0; c < cols; c++)
            {
                var cell = c < Rows[r].Count ? Rows[r][c] : string.Empty;
                cell = cell.Replace("|", "\\|").Replace("\r", " ").Replace("\n", " ").Trim();
                sb.Append(' ').Append(cell).Append(" |");
            }
            sb.AppendLine();

            if (r == 0)
            {
                sb.Append('|');
                for (int c = 0; c < cols; c++)
                    sb.Append(" --- |");
                sb.AppendLine();
            }
        }
        return sb.ToString().TrimEnd();
    }

    public string ToBorderlessTextList()
    {
        var sb = new StringBuilder();
        sb.AppendLine("*Texto da tabela:*");
        sb.AppendLine();
        foreach (var row in Rows)
        {
            var line = string.Join(" | ", row.Where(c => !string.IsNullOrWhiteSpace(c)).Select(c => c.Trim()));
            if (!string.IsNullOrWhiteSpace(line))
                sb.AppendLine($"- {line}");
        }
        return sb.ToString().TrimEnd();
    }
}

public static class TableExtractor
{
    public static List<DetectedTable> ExtractTables(Page page, IReadOnlyList<Word> words)
    {
        var tables = new List<DetectedTable>();
        if (words.Count < 4) return tables;

        // Skip rotated/landscape text pages where letter orientations are mostly rotated
        if (IsMostlyRotated(page)) return tables;

        // 1. Detect ruled tables (grid or APA horizontal lines)
        var ruled = DetectRuledTables(page, words);
        tables.AddRange(ruled);

        // 2. Detect borderless column-aligned tables outside ruled table regions
        var borderless = DetectBorderlessTables(page, words, ruled.Select(t => t.Bounds).ToList());
        tables.AddRange(borderless);

        return tables.OrderByDescending(t => t.Bounds.Top).ToList();
    }

    private static bool IsMostlyRotated(Page page)
    {
        var sample = page.Letters.Take(100).ToList();
        if (sample.Count == 0) return false;
        int rotated = sample.Count(l => l.TextOrientation != TextOrientation.Horizontal);
        return (double)rotated / sample.Count > 0.5;
    }

    private static List<DetectedTable> DetectRuledTables(Page page, IReadOnlyList<Word> words)
    {
        var result = new List<DetectedTable>();
        var horizLines = new List<(double Y, double Left, double Right)>();

        foreach (var path in page.ExperimentalAccess.Paths)
        {
            if (!path.IsStroked && !path.IsFilled) continue;
            var bb = path.GetBoundingRectangle();
            if (!bb.HasValue) continue;
            var r = bb.Value;
            // Thin horizontal line (APA rule or grid row separator)
            if (r.Width >= page.Width * 0.25 && r.Height <= 3.5)
            {
                horizLines.Add((r.Bottom, r.Left, r.Right));
            }
        }

        if (horizLines.Count < 2) return result;

        // Deduplicate horizontal lines within 3 pts vertically
        horizLines = horizLines.OrderByDescending(l => l.Y).ToList();
        var mergedH = new List<(double Y, double Left, double Right)>();
        foreach (var h in horizLines)
        {
            if (mergedH.Count > 0 && Math.Abs(mergedH[^1].Y - h.Y) < 3.0)
            {
                var prev = mergedH[^1];
                mergedH[^1] = (prev.Y, Math.Min(prev.Left, h.Left), Math.Max(prev.Right, h.Right));
            }
            else
            {
                mergedH.Add(h);
            }
        }

        // Group horizontal lines into table bands (gap <= 180 pts between consecutive rules)
        var bands = new List<List<(double Y, double Left, double Right)>>();
        foreach (var h in mergedH)
        {
            if (bands.Count == 0 || bands[^1][^1].Y - h.Y > 180 ||
                h.Right < bands[^1][0].Left - 20 || h.Left > bands[^1][0].Right + 20)
            {
                bands.Add(new List<(double, double, double)> { h });
            }
            else
            {
                bands[^1].Add(h);
            }
        }

        foreach (var band in bands)
        {
            if (band.Count < 2) continue;
            double top = band.Max(b => b.Y) + 4;
            double bottom = band.Min(b => b.Y) - 4;
            double left = band.Min(b => b.Left) - 4;
            double right = band.Max(b => b.Right) + 4;

            if (top - bottom < 18) continue;

            var tableWords = words.Where(w =>
                w.BoundingBox.Left >= left &&
                w.BoundingBox.Right <= right &&
                w.BoundingBox.Bottom >= bottom &&
                w.BoundingBox.Top <= top).ToList();

            if (tableWords.Count < 4) continue;

            var rows = ClusterWordsIntoTableRows(tableWords);
            if (rows.Count >= 2 && rows.Max(r => r.Count) >= 2)
            {
                result.Add(new DetectedTable
                {
                    Bounds = new PdfRectangle(left, bottom, right, top),
                    HasRuledLines = true,
                    Rows = rows
                });
            }
        }

        return result;
    }

    private static List<DetectedTable> DetectBorderlessTables(
        Page page,
        IReadOnlyList<Word> words,
        List<PdfRectangle> excludedRegions)
    {
        var result = new List<DetectedTable>();

        var remaining = words.Where(w => !excludedRegions.Any(r => Intersects(w.BoundingBox, r))).ToList();
        if (remaining.Count < 9) return result;

        // Group into visual lines
        var lines = GroupIntoVisualLines(remaining);
        if (lines.Count < 3) return result;

        // Identify candidate multi-column lines (large internal horizontal gaps, not dot leaders)
        var candidateIndices = new List<int>();
        for (int i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            var text = string.Join(" ", line.Select(w => w.Text));
            if (text.Contains("...") || text.Contains(". . .")) continue;

            var cells = SplitLineIntoCells(line, minGapPts: 14.0);
            if (cells.Count >= 3)
                candidateIndices.Add(i);
        }

        if (candidateIndices.Count < 3) return result;

        // Group contiguous candidate lines (>= 3 rows)
        var runs = new List<List<int>>();
        foreach (var idx in candidateIndices)
        {
            if (runs.Count == 0 || idx > runs[^1][^1] + 1)
                runs.Add(new List<int> { idx });
            else
                runs[^1].Add(idx);
        }

        foreach (var run in runs)
        {
            if (run.Count < 3) continue;

            var runWords = run.SelectMany(i => lines[i]).ToList();
            // Reject code blocks (all monospace)
            if (runWords.All(w => w.Letters.Count > 0 && IsMonospace(w.Letters[0].FontName)))
                continue;

            var rows = run.Select(i => SplitLineIntoCells(lines[i], 14.0)).ToList();
            // Require consistent column structure (at least 60% of rows have >= 3 cells)
            if (rows.Count(r => r.Count >= 3) < Math.Ceiling(rows.Count * 0.6))
                continue;

            // Reject if it looks like normal 2-column prose (cells are very long sentences)
            double avgCellLen = rows.SelectMany(r => r).Average(c => c.Length);
            if (avgCellLen > 45) continue;

            var bounds = new PdfRectangle(
                runWords.Min(w => w.BoundingBox.Left) - 4,
                runWords.Min(w => w.BoundingBox.Bottom) - 4,
                runWords.Max(w => w.BoundingBox.Right) + 4,
                runWords.Max(w => w.BoundingBox.Top) + 4);

            result.Add(new DetectedTable
            {
                Bounds = bounds,
                HasRuledLines = false,
                Rows = rows
            });
        }

        return result;
    }

    private static List<List<string>> ClusterWordsIntoTableRows(List<Word> words)
    {
        var lines = GroupIntoVisualLines(words);
        return lines.Select(line => SplitLineIntoCells(line, minGapPts: 10.0)).Where(r => r.Count > 0).ToList();
    }

    private static List<List<Word>> GroupIntoVisualLines(List<Word> words)
    {
        var sorted = words.OrderByDescending(w => w.BoundingBox.Bottom).ThenBy(w => w.BoundingBox.Left).ToList();
        var lines = new List<List<Word>>();

        foreach (var w in sorted)
        {
            var matched = lines.FirstOrDefault(l => Math.Abs(l[0].BoundingBox.Bottom - w.BoundingBox.Bottom) <= 4.5);
            if (matched != null)
                matched.Add(w);
            else
                lines.Add(new List<Word> { w });
        }

        foreach (var l in lines)
            l.Sort((a, b) => a.BoundingBox.Left.CompareTo(b.BoundingBox.Left));

        return lines.OrderByDescending(l => l[0].BoundingBox.Bottom).ToList();
    }

    private static List<string> SplitLineIntoCells(List<Word> lineWords, double minGapPts)
    {
        if (lineWords.Count == 0) return new List<string>();
        var cells = new List<string>();
        var current = new StringBuilder(lineWords[0].Text);
        double prevRight = lineWords[0].BoundingBox.Right;

        for (int i = 1; i < lineWords.Count; i++)
        {
            double gap = lineWords[i].BoundingBox.Left - prevRight;
            if (gap >= minGapPts)
            {
                cells.Add(current.ToString().Trim());
                current.Clear();
            }
            else
            {
                current.Append(' ');
            }
            current.Append(lineWords[i].Text);
            prevRight = Math.Max(prevRight, lineWords[i].BoundingBox.Right);
        }

        if (current.Length > 0)
            cells.Add(current.ToString().Trim());

        return cells;
    }

    private static bool IsMonospace(string? fontName)
    {
        if (string.IsNullOrWhiteSpace(fontName)) return false;
        var u = fontName.ToUpperInvariant();
        return u.Contains("COURIER") || u.Contains("CONSOLAS") || u.Contains("MONO") || u.Contains("CMTT");
    }

    public static bool Intersects(PdfRectangle a, PdfRectangle b) =>
        a.Left <= b.Right && a.Right >= b.Left && a.Bottom <= b.Top && a.Top >= b.Bottom;
}
