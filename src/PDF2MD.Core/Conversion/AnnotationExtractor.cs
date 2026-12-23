using System.Text;
using PDF2MD.Core.Models;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Annotations;
using UglyToad.PdfPig.Content;

namespace PDF2MD.Core.Conversion;

public static class AnnotationExtractor
{
    public static List<DocumentAnnotation> ExtractFromPdf(PdfDocument document, Dictionary<int, string>? pageLabels = null)
    {
        var list = new List<DocumentAnnotation>();
        for (int p = 1; p <= document.NumberOfPages; p++)
        {
            Page page;
            try
            {
                page = document.GetPage(p);
            }
            catch
            {
                continue;
            }

            IReadOnlyList<Annotation> annotations;
            try
            {
                annotations = page.ExperimentalAccess.GetAnnotations().ToList();
            }
            catch
            {
                continue;
            }

            foreach (var ann in annotations)
            {
                var kind = ann.Type switch
                {
                    AnnotationType.Highlight => "Highlight",
                    AnnotationType.Underline => "Underline",
                    AnnotationType.Squiggly => "Underline",
                    AnnotationType.Text => "Note",
                    AnnotationType.FreeText => "Note",
                    _ => null
                };
                if (kind == null) continue;

                var comment = ann.Content?.Trim();
                string? quoted = null;

                if (kind is "Highlight" or "Underline")
                {
                    var rect = ann.Rectangle;
                    var words = page.GetWords()
                        .Where(w =>
                            w.BoundingBox.Right >= rect.Left - 2 &&
                            w.BoundingBox.Left <= rect.Right + 2 &&
                            w.BoundingBox.Top >= rect.Bottom - 2 &&
                            w.BoundingBox.Bottom <= rect.Top + 2)
                        .OrderByDescending(w => Math.Round(w.BoundingBox.Bottom / 4.0))
                        .ThenBy(w => w.BoundingBox.Left)
                        .Select(w => w.Text)
                        .ToList();

                    if (words.Count > 0)
                        quoted = string.Join(" ", words).Trim();
                }

                if (string.IsNullOrWhiteSpace(quoted) && string.IsNullOrWhiteSpace(comment))
                    continue;

                list.Add(new DocumentAnnotation
                {
                    PageNumber = p,
                    PageLabel = pageLabels != null && pageLabels.TryGetValue(p, out var lbl) ? lbl : p.ToString(),
                    Kind = kind,
                    QuotedText = quoted,
                    Comment = comment,
                    Source = "PDF"
                });
            }
        }
        return list;
    }

    public static string FormatAnnotationsSection(IReadOnlyList<DocumentAnnotation> annotations, bool obsidianFormat)
    {
        if (annotations.Count == 0) return string.Empty;

        var sb = new StringBuilder();
        sb.AppendLine();
        sb.AppendLine("## Anotações e Destaques");
        sb.AppendLine();

        foreach (var a in annotations.OrderBy(x => x.PageNumber))
        {
            var pageTag = !string.IsNullOrWhiteSpace(a.PageLabel) ? $"p. {a.PageLabel}" : $"p. {a.PageNumber}";
            if (obsidianFormat)
            {
                var calloutType = a.Kind == "Note" ? "note" : "quote";
                sb.AppendLine($"> [!{calloutType}] {a.Kind} ({pageTag} — {a.Source})");
                if (!string.IsNullOrWhiteSpace(a.QuotedText))
                    sb.AppendLine($"> {a.QuotedText.Replace("\n", "\n> ")}");
                if (!string.IsNullOrWhiteSpace(a.Comment))
                {
                    if (!string.IsNullOrWhiteSpace(a.QuotedText)) sb.AppendLine(">");
                    sb.AppendLine($"> **Comentário:** {a.Comment.Replace("\n", "\n> ")}");
                }
                sb.AppendLine();
            }
            else
            {
                if (!string.IsNullOrWhiteSpace(a.QuotedText))
                    sb.AppendLine($"> \"{a.QuotedText}\" ({pageTag})");
                if (!string.IsNullOrWhiteSpace(a.Comment))
                    sb.AppendLine($"- **Nota ({pageTag}):** {a.Comment}");
                sb.AppendLine();
            }
        }

        return sb.ToString();
    }
}
