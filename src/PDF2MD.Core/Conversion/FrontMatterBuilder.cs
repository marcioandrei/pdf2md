using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using PDF2MD.Core.Models;
using UglyToad.PdfPig;

namespace PDF2MD.Core.Conversion;

public static partial class FrontMatterBuilder
{
    [GeneratedRegex(@"10\.\d{4,9}/[-._;()/:A-Za-z0-9]+", RegexOptions.Compiled)]
    private static partial Regex DoiRegex();

    [GeneratedRegex(@"\b(19\d{2}|20\d{2})\b", RegexOptions.Compiled)]
    private static partial Regex YearRegex();

    [GeneratedRegex(@"^(?:Palavras-chave|Palavras\s+chave|Keywords|Key\s+words|Descritores)\s*[:\-–—]\s*(.+)$", RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex KeywordsRegex();

    [GeneratedRegex(@"^(Microsoft Word|Untitled|Documento|Slide|PowerPoint|Acrobat|Adobe|LaTeX|PDF|doi:|http)", RegexOptions.IgnoreCase)]
    private static partial Regex JunkTitleRegex();

    public static DocumentMetadata ExtractMetadata(
        PdfDocument document,
        string pdfPath,
        string firstPageText,
        string? largestFirstPageHeading,
        DocumentMetadata? zoteroOverride = null)
    {
        var meta = zoteroOverride?.Clone() ?? new DocumentMetadata();
        meta.PageCount = document.NumberOfPages;
        meta.SourceFileName = Path.GetFileName(pdfPath);
        meta.ConvertedDate = DateTime.Today;

        // 1. Try XMP metadata from publisher
        TryReadXmp(document, meta);

        // 2. First page heuristics (fill only missing fields)
        if (string.IsNullOrWhiteSpace(meta.Title) && !string.IsNullOrWhiteSpace(largestFirstPageHeading))
        {
            var candidate = largestFirstPageHeading.Trim();
            if (candidate.Length >= 4 && candidate.Length <= 300 && !JunkTitleRegex().IsMatch(candidate))
                meta.Title = candidate;
        }

        // Extract DOI from first page
        if (string.IsNullOrWhiteSpace(meta.Doi) && !string.IsNullOrWhiteSpace(firstPageText))
        {
            var m = DoiRegex().Match(firstPageText);
            if (m.Success)
            {
                meta.Doi = m.Value.TrimEnd('.', ',', ';', ')', ']');
                meta.Url ??= $"https://doi.org/{meta.Doi}";
            }
        }

        // Extract Year from first page or PDF CreationDate
        if (!meta.Year.HasValue && !string.IsNullOrWhiteSpace(firstPageText))
        {
            var ym = YearRegex().Match(firstPageText);
            if (ym.Success && int.TryParse(ym.Groups[1].Value, out var yr) && yr >= 1900 && yr <= DateTime.Now.Year + 1)
                meta.Year = yr;
        }

        // Extract Keywords from first page
        if (!string.IsNullOrWhiteSpace(firstPageText))
        {
            var km = KeywordsRegex().Match(firstPageText);
            if (km.Success)
            {
                var raw = km.Groups[1].Value.Trim().TrimEnd('.');
                var parts = raw.Split(new[] { ';', ',', '·', '•', '|' }, StringSplitOptions.RemoveEmptyEntries);
                foreach (var p in parts)
                {
                    var kw = p.Trim().TrimEnd('.');
                    if (kw.Length >= 2 && kw.Length <= 80 && !meta.Keywords.Contains(kw, StringComparer.OrdinalIgnoreCase))
                        meta.Keywords.Add(kw);
                }
            }
        }

        // 3. Fallback to PDF Info dictionary (filtering junk)
        var info = document.Information;
        if (info != null)
        {
            if (string.IsNullOrWhiteSpace(meta.Title) && !string.IsNullOrWhiteSpace(info.Title))
            {
                var t = info.Title.Trim();
                if (!JunkTitleRegex().IsMatch(t) && !t.EndsWith(".docx", StringComparison.OrdinalIgnoreCase) && !t.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase))
                    meta.Title = t;
            }

            if (meta.Authors.Count == 0 && !string.IsNullOrWhiteSpace(info.Author))
            {
                var rawAuthors = info.Author.Split(new[] { ';', ',' }, StringSplitOptions.RemoveEmptyEntries);
                foreach (var a in rawAuthors)
                {
                    var name = a.Trim();
                    if (name.Length >= 3 && !name.Contains('\\') && !name.Equals("Admin", StringComparison.OrdinalIgnoreCase) && !name.Equals("User", StringComparison.OrdinalIgnoreCase))
                        meta.Authors.Add(name);
                }
            }

            if (!meta.Year.HasValue && !string.IsNullOrWhiteSpace(info.CreationDate))
            {
                var dm = YearRegex().Match(info.CreationDate);
                if (dm.Success && int.TryParse(dm.Groups[1].Value, out var yr) && yr >= 1900 && yr <= DateTime.Now.Year + 1)
                    meta.Year = yr;
            }

            if (meta.Keywords.Count == 0 && !string.IsNullOrWhiteSpace(info.Keywords))
            {
                foreach (var k in info.Keywords.Split(new[] { ';', ',' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    var kw = k.Trim();
                    if (kw.Length >= 2 && kw.Length <= 80)
                        meta.Keywords.Add(kw);
                }
            }
        }

        // Final fallback title from filename
        if (string.IsNullOrWhiteSpace(meta.Title))
            meta.Title = Path.GetFileNameWithoutExtension(pdfPath);

        // Deduplicate authors preserving order
        meta.Authors = meta.Authors
            .Select(a => a.Trim())
            .Where(a => !string.IsNullOrWhiteSpace(a))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        return meta;
    }

    private static void TryReadXmp(PdfDocument document, DocumentMetadata meta)
    {
        try
        {
            if (!document.TryGetXmpMetadata(out var xmp) || xmp == null)
                return;

            var xdoc = xmp.GetXDocument();
            if (xdoc == null) return;

            XNamespace dc = "http://purl.org/dc/elements/1.1/";
            XNamespace rdf = "http://www.w3.org/1999/02/22-rdf-syntax-ns#";
            XNamespace prism = "http://prismstandard.org/namespaces/basic/2.0/";

            if (string.IsNullOrWhiteSpace(meta.Title))
            {
                var titleEl = xdoc.Descendants(dc + "title").Descendants(rdf + "li").FirstOrDefault();
                var val = titleEl?.Value.Trim();
                if (!string.IsNullOrWhiteSpace(val) && !JunkTitleRegex().IsMatch(val))
                    meta.Title = val;
            }

            if (meta.Authors.Count == 0)
            {
                var creators = xdoc.Descendants(dc + "creator").Descendants(rdf + "li")
                    .Select(e => e.Value.Trim())
                    .Where(v => !string.IsNullOrWhiteSpace(v))
                    .ToList();
                if (creators.Count > 0)
                    meta.Authors.AddRange(creators);
            }

            if (string.IsNullOrWhiteSpace(meta.Doi))
            {
                var doi = xdoc.Descendants(prism + "doi").FirstOrDefault()?.Value.Trim()
                       ?? xdoc.Descendants(dc + "identifier").Select(e => e.Value).FirstOrDefault(v => v.Contains("10."));
                if (!string.IsNullOrWhiteSpace(doi))
                {
                    var m = DoiRegex().Match(doi);
                    if (m.Success)
                    {
                        meta.Doi = m.Value;
                        meta.Url ??= $"https://doi.org/{meta.Doi}";
                    }
                }
            }

            if (string.IsNullOrWhiteSpace(meta.Journal))
            {
                meta.Journal = xdoc.Descendants(prism + "publicationName").FirstOrDefault()?.Value.Trim();
            }

            if (string.IsNullOrWhiteSpace(meta.Volume))
            {
                meta.Volume = xdoc.Descendants(prism + "volume").FirstOrDefault()?.Value.Trim();
            }

            if (string.IsNullOrWhiteSpace(meta.Issue))
            {
                meta.Issue = xdoc.Descendants(prism + "number").FirstOrDefault()?.Value.Trim();
            }

            if (!meta.Year.HasValue)
            {
                var dateStr = xdoc.Descendants(prism + "publicationDate").FirstOrDefault()?.Value
                           ?? xdoc.Descendants(dc + "date").Descendants(rdf + "li").FirstOrDefault()?.Value;
                if (!string.IsNullOrWhiteSpace(dateStr))
                {
                    var ym = YearRegex().Match(dateStr);
                    if (ym.Success && int.TryParse(ym.Groups[1].Value, out var yr))
                        meta.Year = yr;
                }
            }
        }
        catch
        {
            // Ignore malformed XMP streams
        }
    }

    public static string BuildYaml(DocumentMetadata meta, bool obsidianFormat, string? chapterTitle = null)
    {
        var sb = new StringBuilder();
        sb.AppendLine("---");

        if (!string.IsNullOrWhiteSpace(chapterTitle))
        {
            sb.AppendLine($"title: \"{EscapeYaml(chapterTitle)}\"");
            if (!string.IsNullOrWhiteSpace(meta.Title))
                sb.AppendLine($"book: \"{EscapeYaml(meta.Title)}\"");
        }
        else if (!string.IsNullOrWhiteSpace(meta.Title))
        {
            sb.AppendLine($"title: \"{EscapeYaml(meta.Title)}\"");
        }

        if (meta.Authors.Count > 0)
        {
            sb.AppendLine("author:");
            foreach (var a in meta.Authors)
                sb.AppendLine($"  - \"{EscapeYaml(a)}\"");
        }

        if (meta.Year.HasValue)
            sb.AppendLine($"year: {meta.Year.Value}");
        if (!string.IsNullOrWhiteSpace(meta.Journal))
            sb.AppendLine($"journal: \"{EscapeYaml(meta.Journal)}\"");
        if (!string.IsNullOrWhiteSpace(meta.Volume))
            sb.AppendLine($"volume: \"{EscapeYaml(meta.Volume)}\"");
        if (!string.IsNullOrWhiteSpace(meta.Issue))
            sb.AppendLine($"issue: \"{EscapeYaml(meta.Issue)}\"");
        if (!string.IsNullOrWhiteSpace(meta.PageRange))
            sb.AppendLine($"page: \"{EscapeYaml(meta.PageRange)}\"");
        if (!string.IsNullOrWhiteSpace(meta.ItemType))
            sb.AppendLine($"type: \"{EscapeYaml(meta.ItemType)}\"");
        if (!string.IsNullOrWhiteSpace(meta.CiteKey))
            sb.AppendLine($"citekey: \"{EscapeYaml(meta.CiteKey)}\"");
        if (!string.IsNullOrWhiteSpace(meta.Doi))
            sb.AppendLine($"doi: \"{EscapeYaml(meta.Doi)}\"");
        if (!string.IsNullOrWhiteSpace(meta.Url))
            sb.AppendLine($"url: \"{EscapeYaml(meta.Url)}\"");
        if (!string.IsNullOrWhiteSpace(meta.ZoteroUri))
            sb.AppendLine($"zotero: \"{EscapeYaml(meta.ZoteroUri)}\"");

        if (meta.Keywords.Count > 0)
        {
            sb.AppendLine("keywords:");
            foreach (var k in meta.Keywords)
                sb.AppendLine($"  - \"{EscapeYaml(k)}\"");

            if (obsidianFormat)
            {
                sb.AppendLine("tags:");
                foreach (var k in meta.Keywords)
                {
                    var tag = ToObsidianTag(k);
                    if (!string.IsNullOrWhiteSpace(tag))
                        sb.AppendLine($"  - \"{tag}\"");
                }
            }
        }

        if (meta.PageCount > 0)
            sb.AppendLine($"pages: {meta.PageCount}");
        if (!string.IsNullOrWhiteSpace(meta.SourceFileName))
            sb.AppendLine($"source: \"{EscapeYaml(meta.SourceFileName)}\"");
        sb.AppendLine($"converted: {meta.ConvertedDate:yyyy-MM-dd}");
        sb.AppendLine("---");
        return sb.ToString();
    }

    public static string ToObsidianTag(string keyword)
    {
        var clean = Regex.Replace(keyword.Trim().ToLowerInvariant(), @"[^\p{L}\p{N}\-_/]+", "-");
        clean = Regex.Replace(clean, @"-{2,}", "-").Trim('-');
        return clean;
    }

    private static string EscapeYaml(string s) =>
        s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", " ").Replace("\n", " ");
}
