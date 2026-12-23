namespace PDF2MD.Core.Models;

public sealed class ConversionPreset
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public bool IsBuiltIn { get; set; }

    public ConversionMode Mode { get; set; } = ConversionMode.Detailed;
    public bool EnableOcr { get; set; } = true;
    public string OcrLanguageTag { get; set; } = "pt-BR";
    public bool MarkPages { get; set; } = true;
    public bool IncludeFrontMatter { get; set; } = true;
    public bool BorderedTablesAsImage { get; set; } = false;
    public bool ExtractAnnotations { get; set; } = true;
    public OutputLayout OutputLayout { get; set; } = OutputLayout.OnePerPdf;
    public ExistingFileBehavior ExistingFileBehavior { get; set; } = ExistingFileBehavior.Overwrite;
    public bool ObsidianFormat { get; set; } = false;
    public bool PreserveSubfolderStructure { get; set; } = false;
    public ZoteroNamingPattern ZoteroNamingPattern { get; set; } = ZoteroNamingPattern.OriginalFileName;
    public bool EnableCrossRefLookup { get; set; } = false;

    public void ApplyTo(ConversionOptions opts)
    {
        opts.Mode = Mode;
        opts.EnableOcr = EnableOcr;
        opts.OcrLanguageTag = OcrLanguageTag;
        opts.MarkPages = MarkPages;
        opts.IncludeFrontMatter = IncludeFrontMatter;
        opts.BorderedTablesAsImage = BorderedTablesAsImage;
        opts.ExtractAnnotations = ExtractAnnotations;
        opts.OutputLayout = OutputLayout;
        opts.ExistingFileBehavior = ExistingFileBehavior;
        opts.ObsidianFormat = ObsidianFormat;
        opts.PreserveSubfolderStructure = PreserveSubfolderStructure;
        opts.ZoteroNamingPattern = ZoteroNamingPattern;
        opts.EnableCrossRefLookup = EnableCrossRefLookup;
    }

    public static ConversionPreset FromOptions(string name, string description, ConversionOptions opts)
    {
        return new ConversionPreset
        {
            Name = name,
            Description = description,
            IsBuiltIn = false,
            Mode = opts.Mode,
            EnableOcr = opts.EnableOcr,
            OcrLanguageTag = opts.OcrLanguageTag,
            MarkPages = opts.MarkPages,
            IncludeFrontMatter = opts.IncludeFrontMatter,
            BorderedTablesAsImage = opts.BorderedTablesAsImage,
            ExtractAnnotations = opts.ExtractAnnotations,
            OutputLayout = opts.OutputLayout,
            ExistingFileBehavior = opts.ExistingFileBehavior,
            ObsidianFormat = opts.ObsidianFormat,
            PreserveSubfolderStructure = opts.PreserveSubfolderStructure,
            ZoteroNamingPattern = opts.ZoteroNamingPattern,
            EnableCrossRefLookup = opts.EnableCrossRefLookup
        };
    }

    public static List<ConversionPreset> GetBuiltInPresets() =>
    [
        new ConversionPreset
        {
            Id = "builtin-obsidian-zotero",
            Name = "Zotero → Obsidian",
            Description = "Detalhada, ficha YAML, páginas, anotações, formato Obsidian e pula existentes.",
            IsBuiltIn = true,
            Mode = ConversionMode.Detailed,
            EnableOcr = true,
            OcrLanguageTag = "pt-BR",
            MarkPages = true,
            IncludeFrontMatter = true,
            BorderedTablesAsImage = false,
            ExtractAnnotations = true,
            OutputLayout = OutputLayout.OnePerPdf,
            ExistingFileBehavior = ExistingFileBehavior.Skip,
            ObsidianFormat = true,
            ZoteroNamingPattern = ZoteroNamingPattern.CiteKey
        },
        new ConversionPreset
        {
            Id = "builtin-book-chapters",
            Name = "Livro em capítulos",
            Description = "Detalhada, um .md por capítulo com índice, páginas marcadas e ficha.",
            IsBuiltIn = true,
            Mode = ConversionMode.Detailed,
            EnableOcr = true,
            OcrLanguageTag = "pt-BR",
            MarkPages = true,
            IncludeFrontMatter = true,
            ExtractAnnotations = true,
            OutputLayout = OutputLayout.SplitByChapters,
            ExistingFileBehavior = ExistingFileBehavior.Overwrite,
            ObsidianFormat = false
        },
        new ConversionPreset
        {
            Id = "builtin-fast-reading",
            Name = "Leitura rápida",
            Description = "Rápida (só texto e fórmulas), OCR ligado, páginas marcadas, mesma pasta.",
            IsBuiltIn = true,
            Mode = ConversionMode.Fast,
            EnableOcr = true,
            OcrLanguageTag = "pt-BR",
            MarkPages = true,
            IncludeFrontMatter = true,
            ExtractAnnotations = false,
            OutputLayout = OutputLayout.OnePerPdf,
            ExistingFileBehavior = ExistingFileBehavior.Overwrite,
            ObsidianFormat = false
        },
        new ConversionPreset
        {
            Id = "builtin-weekly-merge",
            Name = "Leituras da semana (juntar)",
            Description = "Detalhada, junta todos os PDFs da lista num único arquivo Markdown.",
            IsBuiltIn = true,
            Mode = ConversionMode.Detailed,
            EnableOcr = true,
            OcrLanguageTag = "pt-BR",
            MarkPages = true,
            IncludeFrontMatter = true,
            ExtractAnnotations = true,
            OutputLayout = OutputLayout.MergeAll,
            ExistingFileBehavior = ExistingFileBehavior.Overwrite,
            ObsidianFormat = false
        }
    ];
}
