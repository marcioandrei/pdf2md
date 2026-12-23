using PDF2MD.Core.Conversion;
using PDF2MD.Core.Integrations;
using PDF2MD.Core.Models;
using Xunit;

namespace PDF2MD.Tests;

public sealed class CoreConversionTests : IDisposable
{
    private readonly string _tempDir;
    private readonly string _samplePdfPath;

    public CoreConversionTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "PDF2MD_Tests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
        _samplePdfPath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "ref", "Manual de uso — PDF para Markdown.pdf"));
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, recursive: true); } catch { }
    }

    [Fact]
    public void TextExtractor_Hyphenation_PreservesPortugueseEnclitics()
    {
        Assert.Equal("desenvolvimento", TextExtractor.JoinHyphenated("desenvolvi-", "mento"));
        Assert.Equal("fazê-lo", TextExtractor.JoinHyphenated("fazê-", "lo"));
        Assert.Equal("dá-se", TextExtractor.JoinHyphenated("dá-", "se"));
        Assert.Equal("texto normal", TextExtractor.JoinHyphenated("texto", "normal"));
    }

    [Fact]
    public void MathExtractor_EscapesCurrencyAndWrapsGreekSymbols()
    {
        var price = MathExtractor.ProcessInlineMathAndEscapeDollars("O preço é $24.95 no site.");
        Assert.Contains(@"\$24.95", price);

        var greek = MathExtractor.ProcessInlineMathAndEscapeDollars("Temos α ≥ 0,70 na amostra.");
        Assert.Contains(@"$\alpha \geq 0{,}70$", greek);

        // Regression test: Greek/math symbol immediately before a letter or en-dash must NEVER loop
        var adj = MathExtractor.ProcessInlineMathAndEscapeDollars("páginas 183–277 e βx + αy e −5.");
        Assert.Contains("183–277", adj);
        Assert.Contains(@"$\beta$x", adj);
        Assert.Contains(@"$\alpha$y", adj);
    }

    [Fact]
    public void FrontMatterBuilder_BuildsYamlWithObsidianTags()
    {
        var meta = new DocumentMetadata
        {
            Title = "Escuta Clínica",
            Authors = new List<string> { "Ana Ribeiro", "João Silva" },
            Year = 2026,
            Doi = "10.1590/teste.2026",
            Keywords = new List<string> { "vínculo terapêutico", "saúde mental" },
            PageCount = 12,
            SourceFileName = "artigo.pdf"
        };

        var yaml = FrontMatterBuilder.BuildYaml(meta, obsidianFormat: true);
        Assert.Contains("title: \"Escuta Clínica\"", yaml);
        Assert.Contains("year: 2026", yaml);
        Assert.Contains("tags:", yaml);
        Assert.Contains("\"vínculo-terapêutico\"", yaml);
    }

    [Fact]
    public void MarkdownAssembler_MergeDemotesHeadingsAndPrefixesFootnotes()
    {
        var doc1 = new ConvertedDocumentPayload
        {
            SourcePdfPath = "a.pdf",
            Metadata = new DocumentMetadata { Title = "Artigo A", Year = 2024 },
            BodyMarkdown = "# Intro\n\nTexto[^1] [p. 1] ^p-1\n\n[^1]: Nota A",
            PageCount = 2
        };
        var doc2 = new ConvertedDocumentPayload
        {
            SourcePdfPath = "b.pdf",
            Metadata = new DocumentMetadata { Title = "Artigo B", Year = 2025 },
            BodyMarkdown = "# Resumo\n\nOutro[^1] [p. 1] ^p-1\n\n[^1]: Nota B",
            PageCount = 3
        };

        var merged = MarkdownAssembler.AssembleMergedDocument(new[] { doc1, doc2 }, "Leituras", new ConversionOptions());
        Assert.Contains("# Artigo A", merged);
        Assert.Contains("## Intro", merged);
        Assert.Contains("[^1-1]", merged);
        Assert.Contains("^d1-p-1", merged);
        Assert.Contains("# Artigo B", merged);
        Assert.Contains("## Resumo", merged);
        Assert.Contains("[^2-1]", merged);
        Assert.Contains("^d2-p-1", merged);
    }

    [Fact]
    public void MarkdownAssembler_SplitByChapters_PreservesUserNotesOnReconvert()
    {
        var bookFolder = Path.Combine(_tempDir, "livro");
        Directory.CreateDirectory(bookFolder);
        var userNotePath = Path.Combine(bookFolder, "00 - Minhas Anotacoes.md");
        File.WriteAllText(userNotePath, "Minhas notas pessoais");

        var payload = new ConvertedDocumentPayload
        {
            SourcePdfPath = "livro.pdf",
            Metadata = new DocumentMetadata { Title = "Meu Livro", Year = 2026 },
            BodyMarkdown = "# Meu Livro\n\nPrefácio.\n\n## Capítulo 1\n\nTexto 1.\n\n## Capítulo 2\n\nTexto 2.",
            PageCount = 10
        };

        var idxPath = MarkdownAssembler.WriteSplitByChapters(payload, bookFolder, "livro", new ConversionOptions());
        Assert.True(File.Exists(idxPath));
        Assert.True(File.Exists(Path.Combine(bookFolder, "01 - Capítulo 1.md")));
        Assert.True(File.Exists(Path.Combine(bookFolder, "02 - Capítulo 2.md")));
        Assert.True(File.Exists(userNotePath));

        var cap1 = File.ReadAllText(Path.Combine(bookFolder, "01 - Capítulo 1.md"));
        Assert.Contains("Próximo →", cap1);
        Assert.Contains("Índice", cap1);

        // Reconvert and confirm user note is untouched
        MarkdownAssembler.WriteSplitByChapters(payload, bookFolder, "livro", new ConversionOptions());
        Assert.Equal("Minhas notas pessoais", File.ReadAllText(userNotePath));
    }

    [Fact]
    public void ZoteroNamingAndStorageGuard_WorkCorrectly()
    {
        var meta = new DocumentMetadata
        {
            FromZotero = true,
            Title = "ADHD Consensus",
            Authors = new List<string> { "Stephen Faraone" },
            Year = 2015,
            CiteKey = "Faraone2015"
        };

        Assert.Equal("Faraone2015", ZoteroService.BuildCustomFileName("doc.pdf", meta, ZoteroNamingPattern.CiteKey));
        Assert.Equal("Faraone (2015) - ADHD Consensus", ZoteroService.BuildCustomFileName("doc.pdf", meta, ZoteroNamingPattern.AuthorYearTitle));
        Assert.True(ZoteroService.IsInsideZoteroStorage(@"C:\Users\marci\Zotero\storage\ABC123\paper.pdf"));
        Assert.False(ZoteroService.IsInsideZoteroStorage(@"C:\Users\marci\Documents\paper.pdf"));
    }

    [Fact]
    public void CsvReportService_WritesUtf8BomAndCleansOldReports()
    {
        var reportDir = Path.Combine(_tempDir, "relatorios");
        Directory.CreateDirectory(reportDir);
        var oldFile = Path.Combine(reportDir, "relatorio-antigo.csv");
        File.WriteAllText(oldFile, "old");
        File.SetLastWriteTime(oldFile, DateTime.Now.AddDays(-60));

        CsvReportService.CleanupOldReports(reportDir, retentionDays: 30);
        Assert.False(File.Exists(oldFile));

        var reportPath = Path.Combine(reportDir, "lote.csv");
        var res = new ConversionResult
        {
            SourcePdfPath = @"C:\docs\teste.pdf",
            OutputMarkdownPath = @"C:\docs\teste.md",
            Status = ConversionStatus.Converted,
            PageCount = 5,
            ElapsedSeconds = 1.25
        };

        var saved = CsvReportService.WriteBatchReport(new[] { res }, reportPath);
        var bytes = File.ReadAllBytes(saved);
        Assert.True(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF);
        var text = File.ReadAllText(saved);
        Assert.Contains("teste.pdf", text);
        Assert.Contains("Convertido", text);
    }

    [Fact]
    public async Task PdfConverter_HandlesCorruptedPdfGracefully()
    {
        var badPdf = Path.Combine(_tempDir, "danificado.pdf");
        await File.WriteAllTextAsync(badPdf, "ISTO NAO E UM PDF VALIDO");

        var converter = new PdfConverter();
        var res = await converter.ConvertSingleAsync(badPdf, new ConversionOptions());

        Assert.Equal(ConversionStatus.Error, res.Status);
        Assert.Contains("inválido ou danificado", res.Detail);
    }

    [Fact]
    public async Task PdfConverter_ConvertsRealSamplePdf_FastAndSkipAndCopy()
    {
        if (!File.Exists(_samplePdfPath)) return;

        var converter = new PdfConverter();
        var opts = new ConversionOptions
        {
            Mode = ConversionMode.Fast,
            MarkPages = true,
            IncludeFrontMatter = true,
            ObsidianFormat = true,
            DestinationMode = DestinationMode.CustomFolder,
            CustomDestinationFolder = _tempDir,
            ExistingFileBehavior = ExistingFileBehavior.Overwrite
        };

        // 1. First conversion
        var r1 = await converter.ConvertSingleAsync(_samplePdfPath, opts);
        Assert.Equal(ConversionStatus.Converted, r1.Status);
        Assert.Equal(22, r1.PageCount);
        Assert.True(File.Exists(r1.OutputMarkdownPath));
        var md = await File.ReadAllTextAsync(r1.OutputMarkdownPath);
        Assert.Contains("---", md);
        Assert.Contains("[p. ", md);
        Assert.Contains("PDF para Markdown", md);

        // 2. Skip existing
        opts.ExistingFileBehavior = ExistingFileBehavior.Skip;
        var r2 = await converter.ConvertSingleAsync(_samplePdfPath, opts);
        Assert.Equal(ConversionStatus.Skipped, r2.Status);

        // 3. Create copy
        opts.ExistingFileBehavior = ExistingFileBehavior.CreateCopy;
        var r3 = await converter.ConvertSingleAsync(_samplePdfPath, opts);
        Assert.Equal(ConversionStatus.Converted, r3.Status);
        Assert.Contains("(2).md", r3.OutputMarkdownPath);
    }

    [Fact]
    public void GraphicsExtractor_ObsidianUniquePrefixPreventsCollisions()
    {
        var opts = new ConversionOptions
        {
            ObsidianFormat = true,
            ObsidianAttachmentsFolder = Path.Combine(_tempDir, "Anexos"),
            ObsidianUseUniquePrefix = true
        };

        var (p1, ref1) = GraphicsExtractor.BuildImageTarget(@"C:\a\artigo.md", @"C:\pasta1\artigo.pdf", "artigo", 1, "imagem", 1, opts);
        var (p2, ref2) = GraphicsExtractor.BuildImageTarget(@"C:\b\artigo.md", @"C:\pasta2\artigo.pdf", "artigo", 1, "imagem", 1, opts);

        Assert.NotEqual(p1, p2);
        Assert.NotEqual(ref1, ref2);
        Assert.StartsWith("![[", ref1);
    }

    [Fact]
    public void VisionAiService_CleanModelResponse_StripsThinkAndCodeFences()
    {
        var raw = "<think>\nAnalisando a equação...\n</think>\n```latex\n\\alpha = \\frac{k}{k-1}\n```";
        var cleaned = VisionAiService.CleanModelResponse(raw);
        Assert.Equal(@"\alpha = \frac{k}{k-1}", cleaned);
    }
}
