namespace PDF2MD.Core.Models;

public sealed class AppConfig
{
    public bool DarkTheme { get; set; } = false;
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
    public OutputLayout OutputLayout { get; set; } = OutputLayout.OnePerPdf;
    public ExistingFileBehavior ExistingFileBehavior { get; set; } = ExistingFileBehavior.Overwrite;

    public bool ObsidianFormat { get; set; } = false;
    public string ObsidianAttachmentsFolder { get; set; } = string.Empty;
    public bool ObsidianUseUniquePrefix { get; set; } = true;

    public ZoteroNamingPattern ZoteroNamingPattern { get; set; } = ZoteroNamingPattern.OriginalFileName;

    public bool EnableCrossRefLookup { get; set; } = false;
    public bool EnableVisionAi { get; set; } = false;
    public string VisionAiEndpoint { get; set; } = "http://localhost:11434/v1/chat/completions";
    public string VisionAiModel { get; set; } = "qwen3-vl:8b";
    public string VisionAiApiKey { get; set; } = string.Empty;

    // Watch folder
    public bool WatchEnabled { get; set; } = false;
    public string WatchFolder { get; set; } = string.Empty;
    public bool WatchIncludeSubfolders { get; set; } = false;
    public bool StartWithWindows { get; set; } = false;
    public DateTime? LastWatchCheckUtc { get; set; }

    // Reports
    public int ReportRetentionDays { get; set; } = 30;

    // Presets
    public List<ConversionPreset> CustomPresets { get; set; } = new();

    public ConversionOptions ToConversionOptions() => new()
    {
        Mode = Mode,
        EnableOcr = EnableOcr,
        OcrLanguageTag = OcrLanguageTag,
        MarkPages = MarkPages,
        IncludeFrontMatter = IncludeFrontMatter,
        BorderedTablesAsImage = BorderedTablesAsImage,
        ExtractAnnotations = ExtractAnnotations,
        DestinationMode = DestinationMode,
        CustomDestinationFolder = CustomDestinationFolder,
        PreserveSubfolderStructure = PreserveSubfolderStructure,
        OutputLayout = OutputLayout,
        ExistingFileBehavior = ExistingFileBehavior,
        ObsidianFormat = ObsidianFormat,
        ObsidianAttachmentsFolder = ObsidianAttachmentsFolder,
        ObsidianUseUniquePrefix = ObsidianUseUniquePrefix,
        ZoteroNamingPattern = ZoteroNamingPattern,
        EnableCrossRefLookup = EnableCrossRefLookup,
        EnableVisionAi = EnableVisionAi,
        VisionAiEndpoint = VisionAiEndpoint,
        VisionAiModel = VisionAiModel,
        VisionAiApiKey = VisionAiApiKey
    };

    public void UpdateFrom(ConversionOptions opts)
    {
        Mode = opts.Mode;
        EnableOcr = opts.EnableOcr;
        OcrLanguageTag = opts.OcrLanguageTag;
        MarkPages = opts.MarkPages;
        IncludeFrontMatter = opts.IncludeFrontMatter;
        BorderedTablesAsImage = opts.BorderedTablesAsImage;
        ExtractAnnotations = opts.ExtractAnnotations;
        DestinationMode = opts.DestinationMode;
        CustomDestinationFolder = opts.CustomDestinationFolder;
        PreserveSubfolderStructure = opts.PreserveSubfolderStructure;
        OutputLayout = opts.OutputLayout;
        ExistingFileBehavior = opts.ExistingFileBehavior;
        ObsidianFormat = opts.ObsidianFormat;
        ObsidianAttachmentsFolder = opts.ObsidianAttachmentsFolder;
        ObsidianUseUniquePrefix = opts.ObsidianUseUniquePrefix;
        ZoteroNamingPattern = opts.ZoteroNamingPattern;
        EnableCrossRefLookup = opts.EnableCrossRefLookup;
        EnableVisionAi = opts.EnableVisionAi;
        VisionAiEndpoint = opts.VisionAiEndpoint;
        VisionAiModel = opts.VisionAiModel;
        VisionAiApiKey = opts.VisionAiApiKey;
    }
}
