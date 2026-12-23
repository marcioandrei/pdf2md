namespace PDF2MD.Core.Models;

public enum ConversionMode
{
    Fast,
    Detailed
}

public enum DestinationMode
{
    SameAsPdf,
    CustomFolder
}

public enum OutputLayout
{
    OnePerPdf,
    MergeAll,
    SplitByChapters
}

public enum ExistingFileBehavior
{
    Overwrite,
    Skip,
    CreateCopy
}

public enum ZoteroNamingPattern
{
    OriginalFileName,
    CiteKey,
    AuthorYearTitle
}

public sealed class ConversionOptions
{
    public ConversionMode Mode { get; set; } = ConversionMode.Detailed;
    public bool EnableOcr { get; set; } = true;
    public string OcrLanguageTag { get; set; } = "pt-BR";
    public bool MarkPages { get; set; } = true;
    public bool IncludeFrontMatter { get; set; } = true;
    public bool BorderedTablesAsImage { get; set; } = false;
    public bool ExtractAnnotations { get; set; } = true;

    public DestinationMode DestinationMode { get; set; } = DestinationMode.SameAsPdf;
    public string CustomDestinationFolder { get; set; } = string.Empty;
    public bool PreserveSubfolderStructure { get; set; } = false;
    public string? BaseInputFolder { get; set; }

    public OutputLayout OutputLayout { get; set; } = OutputLayout.OnePerPdf;
    public string MergeOutputFilePath { get; set; } = string.Empty;
    public ExistingFileBehavior ExistingFileBehavior { get; set; } = ExistingFileBehavior.Overwrite;

    public bool ObsidianFormat { get; set; } = false;
    public string ObsidianAttachmentsFolder { get; set; } = string.Empty;
    public bool ObsidianUseUniquePrefix { get; set; } = true;

    public ZoteroNamingPattern ZoteroNamingPattern { get; set; } = ZoteroNamingPattern.OriginalFileName;

    // Optional online / AI enrichments (disabled by default to keep 100% offline mode)
    public bool EnableCrossRefLookup { get; set; } = false;
    public bool EnableVisionAi { get; set; } = false;
    public string VisionAiEndpoint { get; set; } = "http://localhost:11434/v1/chat/completions";
    public string VisionAiModel { get; set; } = "qwen3-vl:8b";
    public string VisionAiApiKey { get; set; } = string.Empty;

    // Runtime-only (never persisted)
    public string? Password { get; set; }
    public int MaxParallelism { get; set; } = 4;

    public ConversionOptions Clone() => (ConversionOptions)MemberwiseClone();
}
