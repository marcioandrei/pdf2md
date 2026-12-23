using System.IO;
using PDF2MD.Core.Conversion;
using PDF2MD.Core.Integrations;
using PDF2MD.Core.Models;

namespace PDF2MD.App.Services;

public static class CliRunner
{
    public static async Task<int> RunAsync(string[] args)
    {
        // CLI defaults: Fast mode, OCR on, no front matter, no page markers (matches manual)
        var options = new ConversionOptions
        {
            Mode = ConversionMode.Fast,
            EnableOcr = true,
            MarkPages = false,
            IncludeFrontMatter = false,
            ExtractAnnotations = true
        };

        var inputs = new List<string>();
        string? reportPath = null;
        string? mergePath = null;

        for (int i = 0; i < args.Length; i++)
        {
            var a = args[i];
            switch (a.ToLowerInvariant())
            {
                case "--cli":
                    break;
                case "--detalhada":
                case "-d":
                    options.Mode = ConversionMode.Detailed;
                    break;
                case "--paginas":
                case "-p":
                    options.MarkPages = true;
                    break;
                case "--ficha":
                case "-f":
                    options.IncludeFrontMatter = true;
                    break;
                case "--sem-ocr":
                    options.EnableOcr = false;
                    break;
                case "--ocr-idioma" when i + 1 < args.Length:
                    options.OcrLanguageTag = args[++i];
                    break;
                case "--tabelas-imagem":
                    options.BorderedTablesAsImage = true;
                    break;
                case "--sem-anotacoes":
                    options.ExtractAnnotations = false;
                    break;
                case "--obsidian":
                    options.ObsidianFormat = true;
                    break;
                case "--anexos" when i + 1 < args.Length:
                    options.ObsidianAttachmentsFolder = args[++i];
                    break;
                case "--out":
                case "-o":
                    if (i + 1 < args.Length)
                    {
                        options.DestinationMode = DestinationMode.CustomFolder;
                        options.CustomDestinationFolder = args[++i];
                    }
                    break;
                case "--manter-subpastas":
                    options.PreserveSubfolderStructure = true;
                    break;
                case "--existente" when i + 1 < args.Length:
                    var val = args[++i].ToLowerInvariant();
                    options.ExistingFileBehavior = val switch
                    {
                        "pular" => ExistingFileBehavior.Skip,
                        "copia" => ExistingFileBehavior.CreateCopy,
                        _ => ExistingFileBehavior.Overwrite
                    };
                    break;
                case "--senha" when i + 1 < args.Length:
                    options.Password = args[++i];
                    break;
                case "--capitulos":
                    options.OutputLayout = OutputLayout.SplitByChapters;
                    break;
                case "--juntar" when i + 1 < args.Length:
                    options.OutputLayout = OutputLayout.MergeAll;
                    mergePath = args[++i];
                    break;
                case "--crossref":
                    options.EnableCrossRefLookup = true;
                    break;
                case "--relatorio" when i + 1 < args.Length:
                    reportPath = args[++i];
                    break;
                case "--registrar":
                    ShellIntegrationService.RegisterContextMenu();
                    Console.WriteLine("Menu do botão direito registrado com sucesso.");
                    return 0;
                case "--remover-registro":
                    ShellIntegrationService.UnregisterContextMenu();
                    Console.WriteLine("Menu do botão direito removido.");
                    return 0;
                case "--help":
                case "-h":
                    PrintHelp();
                    return 0;
                default:
                    if (!a.StartsWith('-'))
                        inputs.Add(a);
                    break;
            }
        }

        // Expand input files & folders
        var pdfFiles = new List<string>();
        foreach (var inp in inputs)
        {
            if (File.Exists(inp) && inp.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase))
            {
                pdfFiles.Add(Path.GetFullPath(inp));
            }
            else if (Directory.Exists(inp))
            {
                options.BaseInputFolder ??= Path.GetFullPath(inp);
                pdfFiles.AddRange(Directory.EnumerateFiles(inp, "*.pdf", SearchOption.AllDirectories)
                    .Select(Path.GetFullPath));
            }
        }

        pdfFiles = pdfFiles.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (pdfFiles.Count == 0)
        {
            Console.Error.WriteLine("Nenhum arquivo PDF encontrado.");
            return 1;
        }

        var converter = new PdfConverter();
        List<ConversionResult> results;

        if (options.OutputLayout == OutputLayout.MergeAll && !string.IsNullOrWhiteSpace(mergePath))
        {
            var items = pdfFiles.Select(p => (p, (DocumentMetadata?)null, options.Password)).ToList();
            var (resList, mergedFile) = await converter.ConvertAndMergeAsync(items, mergePath, options, (idx, r) =>
            {
                Console.WriteLine($"[{idx + 1}/{pdfFiles.Count}] {Path.GetFileName(r.SourcePdfPath)}: {r.DisplaySummary}");
            });
            results = resList;
            if (mergedFile != null)
                Console.WriteLine($"Arquivo unido gravado em: {mergedFile}");
        }
        else
        {
            results = new List<ConversionResult>();
            foreach (var pdf in pdfFiles)
            {
                var r = await converter.ConvertSingleAsync(pdf, options);
                results.Add(r);
                Console.WriteLine($"{Path.GetFileName(pdf)}: {r.DisplaySummary}");
            }
        }

        if (!string.IsNullOrWhiteSpace(reportPath))
        {
            var savedReport = CsvReportService.WriteBatchReport(results, reportPath);
            Console.WriteLine($"Relatório CSV gravado em: {savedReport}");
        }

        bool anyFailed = results.Any(r => r.Status is ConversionStatus.Error or ConversionStatus.PasswordRequired or ConversionStatus.Warning);
        return anyFailed ? 1 : 0;
    }

    private static void PrintHelp()
    {
        Console.WriteLine("PDF2MD — Conversor em lote de PDF para Markdown (linha de comando)");
        Console.WriteLine("Uso: PDF2MD.exe --cli [opções] <arquivo.pdf|pasta> ...");
        Console.WriteLine("Opções:");
        Console.WriteLine("  -d, --detalhada              Conversão detalhada (imagens, tabelas, gráficos, links)");
        Console.WriteLine("  -p, --paginas                Marca páginas: [p. 12]");
        Console.WriteLine("  -f, --ficha                  Ficha bibliográfica YAML no topo");
        Console.WriteLine("  --sem-ocr                    Desativa OCR em páginas digitalizadas");
        Console.WriteLine("  --ocr-idioma <tag>           Idioma do OCR (ex.: pt-BR, en-US)");
        Console.WriteLine("  --tabelas-imagem             Salva também imagem das tabelas Markdown");
        Console.WriteLine("  --sem-anotacoes              Não extrai anotações/destaques");
        Console.WriteLine("  --obsidian                   Formato Obsidian (![[img]], tags, ^p-12)");
        Console.WriteLine("  --anexos <pasta>             Pasta central de anexos do Obsidian");
        Console.WriteLine("  -o, --out <pasta>            Pasta de destino dos .md");
        Console.WriteLine("  --manter-subpastas           Preserva subpastas na pasta de destino");
        Console.WriteLine("  --existente substituir|pular|copia");
        Console.WriteLine("  --senha <senha>              Senha para PDFs protegidos");
        Console.WriteLine("  --capitulos                  Um .md por capítulo");
        Console.WriteLine("  --juntar <arquivo.md>        Junta todos os PDFs num único .md");
        Console.WriteLine("  --crossref                   Enriquece ficha via CrossRef usando DOI");
        Console.WriteLine("  --relatorio <arquivo.csv>    Grava relatório CSV");
        Console.WriteLine("  --registrar / --remover-registro");
    }
}
