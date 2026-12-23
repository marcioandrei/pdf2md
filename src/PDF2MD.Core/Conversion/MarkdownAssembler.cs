using System.Text;
using System.Text.RegularExpressions;
using PDF2MD.Core.Models;

namespace PDF2MD.Core.Conversion;

public sealed class ConvertedDocumentPayload
{
    public string SourcePdfPath { get; init; } = string.Empty;
    public DocumentMetadata Metadata { get; init; } = new();
    public string BodyMarkdown { get; init; } = string.Empty;
    public int PageCount { get; init; }
    public int ImageCount { get; init; }
    public int TableCount { get; init; }
    public int FormulaCount { get; init; }
    public int AnnotationCount { get; init; }
    public int OcrPageCount { get; init; }
    public int UnreadablePageCount { get; init; }
}

public static partial class MarkdownAssembler
{
    [GeneratedRegex(@"^(#{1,6})\s+(.+)$", RegexOptions.Multiline)]
    private static partial Regex HeadingRegex();

    [GeneratedRegex(@"\[\^(\d+)\]")]
    private static partial Regex FootnoteRefRegex();

    [GeneratedRegex(@"\^p-([a-zA-Z0-9\-]+)")]
    private static partial Regex PageAnchorRegex();

    public static void WriteAtomic(string path, string content)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        var tempPath = Path.Combine(dir ?? ".", $".{Path.GetFileName(path)}.{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllText(tempPath, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            File.Move(tempPath, path, overwrite: true);
        }
        catch
        {
            try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { }
            throw;
        }
    }

    public static string AssembleSingleDocument(ConvertedDocumentPayload doc, ConversionOptions options)
    {
        var sb = new StringBuilder();
        if (options.IncludeFrontMatter)
        {
            sb.Append(FrontMatterBuilder.BuildYaml(doc.Metadata, options.ObsidianFormat));
            sb.AppendLine();
        }
        sb.Append(doc.BodyMarkdown.Trim());
        sb.AppendLine();
        return sb.ToString();
    }

    public static string AssembleMergedDocument(
        IReadOnlyList<ConvertedDocumentPayload> docs,
        string mergeTitle,
        ConversionOptions options)
    {
        var sb = new StringBuilder();
        if (options.IncludeFrontMatter)
        {
            sb.AppendLine("---");
            sb.AppendLine($"title: \"{mergeTitle.Replace("\"", "\\\"")}\"");
            sb.AppendLine("sources:");
            foreach (var d in docs)
                sb.AppendLine($"  - \"{Path.GetFileName(d.SourcePdfPath).Replace("\"", "\\\"")}\"");
            sb.AppendLine($"pages: {docs.Sum(d => d.PageCount)}");
            sb.AppendLine($"converted: {DateTime.Today:yyyy-MM-dd}");
            sb.AppendLine("---");
            sb.AppendLine();
        }

        for (int i = 0; i < docs.Count; i++)
        {
            var d = docs[i];
            int docNum = i + 1;
            var title = !string.IsNullOrWhiteSpace(d.Metadata.Title)
                ? d.Metadata.Title
                : Path.GetFileNameWithoutExtension(d.SourcePdfPath);

            sb.AppendLine($"# {title}");
            sb.AppendLine();

            var subParts = new List<string>();
            if (d.Metadata.Authors.Count > 0) subParts.Add(string.Join("; ", d.Metadata.Authors));
            if (d.Metadata.Year.HasValue) subParts.Add(d.Metadata.Year.Value.ToString());
            subParts.Add(Path.GetFileName(d.SourcePdfPath));
            sb.AppendLine($"*{string.Join(" — ", subParts)}*");
            sb.AppendLine();

            // Demote headings so highest level inside each document is always ##
            var body = DemoteHeadingsToStartAtH2(d.BodyMarkdown);
            // Prefix footnotes and page anchors with doc number so they never collide
            body = FootnoteRefRegex().Replace(body, $"[^{docNum}-$1]");
            body = PageAnchorRegex().Replace(body, $"^d{docNum}-p-$1");

            sb.AppendLine(body.Trim());
            sb.AppendLine();
            if (i < docs.Count - 1)
            {
                sb.AppendLine("---");
                sb.AppendLine();
            }
        }

        return sb.ToString();
    }

    public static string WriteSplitByChapters(
        ConvertedDocumentPayload doc,
        string bookFolder,
        string bookBaseName,
        ConversionOptions options)
    {
        Directory.CreateDirectory(bookFolder);
        var indexPath = Path.Combine(bookFolder, $"{GraphicsExtractor.SanitizeFileName(bookBaseName)}.md");

        // Find chapter split heading level (highest level that repeats >= 2 times, ignoring first H1 title)
        var headings = HeadingRegex().Matches(doc.BodyMarkdown)
            .Select(m => (Index: m.Index, Level: m.Groups[1].Value.Length, Title: m.Groups[2].Value.Trim()))
            .ToList();

        var candidateHeadings = headings.Count > 1 && headings[0].Level == 1
            ? headings.Skip(1).ToList()
            : headings;

        int? splitLevel = candidateHeadings
            .GroupBy(h => h.Level)
            .Where(g => g.Count() >= 2)
            .OrderBy(g => g.Key)
            .Select(g => (int?)g.Key)
            .FirstOrDefault();

        // If no repeating headings, write single file
        if (!splitLevel.HasValue)
        {
            WriteAtomic(indexPath, AssembleSingleDocument(doc, options));
            return indexPath;
        }

        // Safely clean only chapter files listed in previous index (never delete user notes!)
        CleanPreviouslyGeneratedChapters(indexPath, bookFolder);

        var chapterStarts = candidateHeadings.Where(h => h.Level == splitLevel.Value).ToList();
        var preamble = doc.BodyMarkdown[..chapterStarts[0].Index].Trim();

        var chapterFiles = new List<(string FileName, string Title)>();
        for (int i = 0; i < chapterStarts.Count; i++)
        {
            var start = chapterStarts[i].Index;
            var end = i + 1 < chapterStarts.Count ? chapterStarts[i + 1].Index : doc.BodyMarkdown.Length;
            var title = chapterStarts[i].Title;
            var safeTitle = GraphicsExtractor.SanitizeFileName(title);
            if (safeTitle.Length > 60) safeTitle = safeTitle[..60].Trim();
            var fileName = $"{i + 1:00} - {safeTitle}.md";
            chapterFiles.Add((fileName, title));
        }

        for (int i = 0; i < chapterStarts.Count; i++)
        {
            var start = chapterStarts[i].Index;
            var end = i + 1 < chapterStarts.Count ? chapterStarts[i + 1].Index : doc.BodyMarkdown.Length;
            var content = doc.BodyMarkdown[start..end].Trim();
            var (fileName, title) = chapterFiles[i];

            var chapSb = new StringBuilder();
            if (options.IncludeFrontMatter)
            {
                chapSb.Append(FrontMatterBuilder.BuildYaml(doc.Metadata, options.ObsidianFormat, chapterTitle: title));
                chapSb.AppendLine();
            }
            chapSb.AppendLine(content);
            chapSb.AppendLine();
            chapSb.AppendLine("---");

            var nav = new List<string>();
            if (i > 0) nav.Add($"[← Anterior]({Uri.EscapeDataString(chapterFiles[i - 1].FileName)})");
            nav.Add($"[Índice]({Uri.EscapeDataString(Path.GetFileName(indexPath))})");
            if (i + 1 < chapterFiles.Count) nav.Add($"[Próximo →]({Uri.EscapeDataString(chapterFiles[i + 1].FileName)})");
            chapSb.AppendLine(string.Join(" · ", nav));

            WriteAtomic(Path.Combine(bookFolder, fileName), chapSb.ToString());
        }

        // Write Index file
        var idxSb = new StringBuilder();
        if (options.IncludeFrontMatter)
        {
            idxSb.Append(FrontMatterBuilder.BuildYaml(doc.Metadata, options.ObsidianFormat));
            idxSb.AppendLine();
        }
        idxSb.AppendLine($"# {doc.Metadata.Title ?? bookBaseName}");
        idxSb.AppendLine();
        if (!string.IsNullOrWhiteSpace(preamble))
        {
            idxSb.AppendLine(preamble);
            idxSb.AppendLine();
        }
        idxSb.AppendLine("## Capítulos");
        idxSb.AppendLine();
        foreach (var (fileName, title) in chapterFiles)
        {
            idxSb.AppendLine($"- [{title}]({Uri.EscapeDataString(fileName)})");
        }

        WriteAtomic(indexPath, idxSb.ToString());
        return indexPath;
    }

    private static void CleanPreviouslyGeneratedChapters(string indexPath, string bookFolder)
    {
        if (!File.Exists(indexPath)) return;
        try
        {
            var text = File.ReadAllText(indexPath);
            var matches = Regex.Matches(text, @"^- \[.+?\]\(([^)]+\.md)\)$", RegexOptions.Multiline);
            foreach (Match m in matches)
            {
                var fname = Uri.UnescapeDataString(m.Groups[1].Value);
                var full = Path.Combine(bookFolder, fname);
                if (File.Exists(full) && Path.GetFullPath(full).StartsWith(Path.GetFullPath(bookFolder), StringComparison.OrdinalIgnoreCase))
                {
                    try { File.Delete(full); } catch { }
                }
            }
        }
        catch { }
    }

    private static string DemoteHeadingsToStartAtH2(string markdown)
    {
        var matches = HeadingRegex().Matches(markdown);
        if (matches.Count == 0) return markdown;
        int minLevel = matches.Min(m => m.Groups[1].Value.Length);
        int shift = 2 - minLevel;
        if (shift == 0) return markdown;

        return HeadingRegex().Replace(markdown, m =>
        {
            int newLevel = Math.Clamp(m.Groups[1].Value.Length + shift, 2, 6);
            return $"{new string('#', newLevel)} {m.Groups[2].Value}";
        });
    }
}
