namespace PDF2MD.Core.Models;

public sealed class DocumentAnnotation
{
    public int PageNumber { get; set; }
    public string? PageLabel { get; set; }
    public string Kind { get; set; } = "Highlight"; // Highlight, Note, Underline
    public string? QuotedText { get; set; }
    public string? Comment { get; set; }
    public string? Color { get; set; }
    public string? Author { get; set; }
    public string Source { get; set; } = "PDF"; // PDF or Zotero
}

public sealed class DocumentMetadata
{
    public string? Title { get; set; }
    public List<string> Authors { get; set; } = new();
    public int? Year { get; set; }
    public string? Journal { get; set; }
    public string? Volume { get; set; }
    public string? Issue { get; set; }
    public string? PageRange { get; set; }
    public string? ItemType { get; set; }
    public string? CiteKey { get; set; }
    public string? Doi { get; set; }
    public string? Url { get; set; }
    public string? ZoteroUri { get; set; }
    public List<string> Keywords { get; set; } = new();
    public int PageCount { get; set; }
    public string SourceFileName { get; set; } = string.Empty;
    public DateTime ConvertedDate { get; set; } = DateTime.Today;
    public bool FromZotero { get; set; }
    public List<DocumentAnnotation> ZoteroAnnotations { get; set; } = new();

    public DocumentMetadata Clone()
    {
        return new DocumentMetadata
        {
            Title = Title,
            Authors = new List<string>(Authors),
            Year = Year,
            Journal = Journal,
            Volume = Volume,
            Issue = Issue,
            PageRange = PageRange,
            ItemType = ItemType,
            CiteKey = CiteKey,
            Doi = Doi,
            Url = Url,
            ZoteroUri = ZoteroUri,
            Keywords = new List<string>(Keywords),
            PageCount = PageCount,
            SourceFileName = SourceFileName,
            ConvertedDate = ConvertedDate,
            FromZotero = FromZotero,
            ZoteroAnnotations = new List<DocumentAnnotation>(ZoteroAnnotations)
        };
    }
}
