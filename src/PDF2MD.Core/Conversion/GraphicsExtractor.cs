using System.Security.Cryptography;
using System.Text;
using PDF2MD.Core.Models;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Actions;
using UglyToad.PdfPig.Annotations;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;

namespace PDF2MD.Core.Conversion;

public sealed class ExtractedVisual
{
    public int PageNumber { get; init; }
    public PdfRectangle Bounds { get; init; }
    public string Kind { get; init; } = "imagem"; // imagem, figura, tabela, formula
    public string Caption { get; init; } = string.Empty;
    public string FilePath { get; set; } = string.Empty;
    public string MarkdownReference { get; set; } = string.Empty;
}

public sealed class ExtractedHyperlink
{
    public PdfRectangle Bounds { get; init; }
    public string Uri { get; init; } = string.Empty;
}

public static class GraphicsExtractor
{
    /// <summary>
    /// Samples up to the first 15 pages to find decorative logos appearing on >= 3 pages,
    /// without decompressing image streams across the entire document.
    /// </summary>
    public static HashSet<string> FindRepeatedLogoSignatures(PdfDocument document)
    {
        var counts = new Dictionary<string, HashSet<int>>();
        int sampleLimit = Math.Min(document.NumberOfPages, 15);
        for (int p = 1; p <= sampleLimit; p++)
        {
            try
            {
                var page = document.GetPage(p);
                foreach (var img in page.GetImages())
                {
                    var sig = GetImageSignature(img);
                    if (!counts.TryGetValue(sig, out var pages))
                    {
                        pages = new HashSet<int>();
                        counts[sig] = pages;
                    }
                    pages.Add(p);
                }
            }
            catch { }
        }
        return counts.Where(kv => kv.Value.Count >= 3).Select(kv => kv.Key).ToHashSet();
    }

    public static string GetImageSignature(IPdfImage img)
    {
        var w = img.WidthInSamples;
        var h = img.HeightInSamples;
        var len = img.RawBytes.Length;
        return $"{w}x{h}:{len}";
    }

    public static List<PdfRectangle> DetectEmbeddedImages(Page page, HashSet<string> ignoredSignatures)
    {
        var rects = new List<PdfRectangle>();
        try
        {
            foreach (var img in page.GetImages())
            {
                if (ignoredSignatures.Contains(GetImageSignature(img)))
                    continue;
                var bb = img.Bounds;
                // Skip tiny decorative bullets/icons (< 24x24 pts) or degenerate bounds
                if (bb.Width < 24 || bb.Height < 24) continue;
                if (bb.Width > page.Width * 1.5 || bb.Height > page.Height * 1.5) continue;
                rects.Add(bb);
                if (rects.Count >= 16) break;
            }
        }
        catch { }
        return rects;
    }

    /// <summary>
    /// Detects clustered vector graphics (charts/diagrams) that are not ruled tables.
    /// </summary>
    public static List<PdfRectangle> DetectVectorFigures(Page page, IReadOnlyList<PdfRectangle> excludedTableBounds)
    {
        var paths = new List<PdfRectangle>();
        foreach (var path in page.ExperimentalAccess.Paths)
        {
            if (!path.IsStroked && !path.IsFilled) continue;
            var bb = path.GetBoundingRectangle();
            if (!bb.HasValue) continue;
            var r = bb.Value;
            // Ignore full-page borders or tiny hairlines
            if (r.Width > page.Width * 0.92 && r.Height > page.Height * 0.92) continue;
            if (r.Width < 2 && r.Height < 2) continue;
            if (excludedTableBounds.Any(tb => TableExtractor.Intersects(r, tb))) continue;
            paths.Add(r);
        }

        if (paths.Count < 8) return new List<PdfRectangle>();

        // Cluster nearby vector paths (within 18 pts)
        var clusters = new List<(PdfRectangle Bounds, int Count)>();
        foreach (var r in paths)
        {
            int mergedIdx = -1;
            for (int i = 0; i < clusters.Count; i++)
            {
                var c = clusters[i].Bounds;
                var expanded = new PdfRectangle(c.Left - 18, c.Bottom - 18, c.Right + 18, c.Top + 18);
                if (TableExtractor.Intersects(expanded, r))
                {
                    mergedIdx = i;
                    break;
                }
            }

            if (mergedIdx >= 0)
            {
                var prev = clusters[mergedIdx];
                var union = new PdfRectangle(
                    Math.Min(prev.Bounds.Left, r.Left),
                    Math.Min(prev.Bounds.Bottom, r.Bottom),
                    Math.Max(prev.Bounds.Right, r.Right),
                    Math.Max(prev.Bounds.Top, r.Top));
                clusters[mergedIdx] = (union, prev.Count + 1);
            }
            else
            {
                clusters.Add((r, 1));
            }
        }

        // Keep clusters with enough vector primitives and reasonable chart size
        return clusters
            .Where(c => c.Count >= 10 && c.Bounds.Width >= 80 && c.Bounds.Height >= 60)
            .Select(c => new PdfRectangle(
                Math.Max(0, c.Bounds.Left - 24),
                Math.Max(0, c.Bounds.Bottom - 20),
                Math.Min(page.Width, c.Bounds.Right + 16),
                Math.Min(page.Height, c.Bounds.Top + 16)))
            .ToList();
    }

    public static List<ExtractedHyperlink> ExtractHyperlinks(Page page)
    {
        var links = new List<ExtractedHyperlink>();
        try
        {
            foreach (var ann in page.ExperimentalAccess.GetAnnotations())
            {
                if (ann.Type != AnnotationType.Link) continue;
                var uri = ann.Action?.Type == ActionType.URI
                    ? (ann.Action as UriAction)?.Uri
                    : null;
                if (!string.IsNullOrWhiteSpace(uri) &&
                    (uri.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                     uri.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
                     uri.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase)))
                {
                    links.Add(new ExtractedHyperlink { Bounds = ann.Rectangle, Uri = uri });
                }
            }
        }
        catch
        {
            // Ignore malformed link annotations
        }
        return links;
    }

    public static (string FullPath, string MarkdownRef) BuildImageTarget(
        string mdFilePath,
        string pdfPath,
        string docBaseName,
        int pageNumber,
        string kind,
        int indexOnPage,
        ConversionOptions options,
        string? citeKey = null,
        string? mergeSubfolder = null)
    {
        var mdDir = Path.GetDirectoryName(mdFilePath) ?? ".";
        var captionKind = kind switch
        {
            "figura" => "Figura",
            "tabela" => "Tabela",
            "formula" => "Fórmula",
            _ => "Imagem"
        };

        if (options.ObsidianFormat)
        {
            string prefix = !string.IsNullOrWhiteSpace(citeKey)
                ? SanitizeFileName(citeKey)
                : options.ObsidianUseUniquePrefix
                    ? $"{SanitizeFileName(docBaseName)}-{ShortHash(pdfPath)}"
                    : SanitizeFileName(docBaseName);

            var fileName = $"{prefix} - p{pageNumber:000} - {kind} {indexOnPage}.png";
            var imgDir = !string.IsNullOrWhiteSpace(options.ObsidianAttachmentsFolder)
                ? options.ObsidianAttachmentsFolder
                : Path.Combine(mdDir, $"{SanitizeFileName(docBaseName)}_imagens");

            if (!string.IsNullOrWhiteSpace(mergeSubfolder))
                imgDir = Path.Combine(imgDir, mergeSubfolder);

            return (Path.Combine(imgDir, fileName), $"![[{fileName}]]");
        }
        else
        {
            var folderName = $"{SanitizeFileName(docBaseName)}_imagens";
            var imgDir = Path.Combine(mdDir, folderName);
            var relFolder = folderName;

            if (!string.IsNullOrWhiteSpace(mergeSubfolder))
            {
                imgDir = Path.Combine(imgDir, mergeSubfolder);
                relFolder = $"{folderName}/{mergeSubfolder}";
            }

            var fileName = $"pagina-{pageNumber:000}-{kind}-{indexOnPage}.png";
            var relPath = $"{relFolder}/{fileName}".Replace(" ", "%20");
            return (Path.Combine(imgDir, fileName), $"![{captionKind} (página {pageNumber})]({relPath})");
        }
    }

    public static void CleanOldImagesForDocument(string mdFilePath, string pdfPath, string docBaseName, ConversionOptions options, string? citeKey = null)
    {
        try
        {
            var mdDir = Path.GetDirectoryName(mdFilePath) ?? ".";
            if (options.ObsidianFormat && !string.IsNullOrWhiteSpace(options.ObsidianAttachmentsFolder))
            {
                if (!Directory.Exists(options.ObsidianAttachmentsFolder)) return;
                string prefix = !string.IsNullOrWhiteSpace(citeKey)
                    ? SanitizeFileName(citeKey)
                    : options.ObsidianUseUniquePrefix
                        ? $"{SanitizeFileName(docBaseName)}-{ShortHash(pdfPath)}"
                        : SanitizeFileName(docBaseName);

                foreach (var f in Directory.EnumerateFiles(options.ObsidianAttachmentsFolder, $"{prefix} - p*.png"))
                {
                    try { File.Delete(f); } catch { }
                }
            }
            else
            {
                var imgDir = Path.Combine(mdDir, $"{SanitizeFileName(docBaseName)}_imagens");
                if (Directory.Exists(imgDir))
                    Directory.Delete(imgDir, recursive: true);
            }
        }
        catch
        {
            // Non-fatal
        }
    }

    public static string ShortHash(string input)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(input.ToLowerInvariant()));
        return Convert.ToHexString(bytes)[..4].ToLowerInvariant();
    }

    public static string SanitizeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var sb = new StringBuilder(name.Length);
        foreach (var ch in name)
            sb.Append(invalid.Contains(ch) ? '_' : ch);
        return sb.ToString().Trim().TrimEnd('.');
    }
}
