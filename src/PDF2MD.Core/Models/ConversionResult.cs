namespace PDF2MD.Core.Models;

public enum ConversionStatus
{
    Queued,
    Converting,
    Converted,
    Warning,
    Error,
    Skipped,
    PasswordRequired,
    Cancelled
}

public sealed class ConversionResult
{
    public DateTime Timestamp { get; set; } = DateTime.Now;
    public string SourcePdfPath { get; set; } = string.Empty;
    public string OutputMarkdownPath { get; set; } = string.Empty;
    public ConversionStatus Status { get; set; } = ConversionStatus.Queued;
    public string Detail { get; set; } = string.Empty;
    public int PageCount { get; set; }
    public int ImageCount { get; set; }
    public int TableCount { get; set; }
    public int FormulaCount { get; set; }
    public int AnnotationCount { get; set; }
    public int OcrPageCount { get; set; }
    public int UnreadablePageCount { get; set; }
    public double ElapsedSeconds { get; set; }
    public string? GeneratedMarkdownPreview { get; set; }

    public string StatusLabel => Status switch
    {
        ConversionStatus.Queued => "Na fila",
        ConversionStatus.Converting => "Convertendo...",
        ConversionStatus.Converted => "Convertido",
        ConversionStatus.Warning => "Aviso",
        ConversionStatus.Error => "Erro",
        ConversionStatus.Skipped => "Pulado",
        ConversionStatus.PasswordRequired => "Pede senha",
        ConversionStatus.Cancelled => "Interrompido",
        _ => Status.ToString()
    };

    public string DisplaySummary
    {
        get
        {
            if (Status == ConversionStatus.Converted)
            {
                var parts = new List<string> { $"{PageCount} pág." };
                if (ImageCount > 0) parts.Add($"{ImageCount} img.");
                if (TableCount > 0) parts.Add($"{TableCount} tab.");
                if (OcrPageCount > 0) parts.Add($"{OcrPageCount} OCR");
                if (AnnotationCount > 0) parts.Add($"{AnnotationCount} anot.");
                return $"Convertido ({string.Join(", ", parts)})";
            }
            if (Status == ConversionStatus.PasswordRequired)
            {
                return string.IsNullOrWhiteSpace(Detail) ? "Pede senha — clique duas vezes" : Detail;
            }
            return string.IsNullOrWhiteSpace(Detail) ? StatusLabel : Detail;
        }
    }
}
