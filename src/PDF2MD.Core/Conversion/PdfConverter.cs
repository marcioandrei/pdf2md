using System.Diagnostics;
using System.Text;
using PDF2MD.Core.Integrations;
using PDF2MD.Core.Models;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Exceptions;

namespace PDF2MD.Core.Conversion;

public sealed class PdfConverter
{
    public async Task<ConversionResult> ConvertSingleAsync(
        string pdfPath,
        ConversionOptions options,
        DocumentMetadata? zoteroMetadata = null,
        string? mergeSubfolder = null,
        bool previewOnly = false,
        Action<int, int>? onPageProgress = null,
        CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        var result = new ConversionResult
        {
            Timestamp = DateTime.Now,
            SourcePdfPath = pdfPath
        };

        if (!File.Exists(pdfPath))
        {
            result.Status = ConversionStatus.Error;
            result.Detail = "Arquivo PDF não encontrado";
            return result;
        }

        // Resolve destination path
        string outputMdPath = ResolveOutputMarkdownPath(pdfPath, options, zoteroMetadata);
        string docBaseName = Path.GetFileNameWithoutExtension(outputMdPath);

        if (!previewOnly && options.OutputLayout != OutputLayout.MergeAll)
        {
            var checkPath = options.OutputLayout == OutputLayout.SplitByChapters
                ? Path.Combine(Path.GetDirectoryName(outputMdPath)!, docBaseName, $"{docBaseName}.md")
                : outputMdPath;

            if (File.Exists(checkPath))
            {
                if (options.ExistingFileBehavior == ExistingFileBehavior.Skip)
                {
                    result.Status = ConversionStatus.Skipped;
                    result.Detail = "Pulado — .md já existe";
                    result.OutputMarkdownPath = checkPath;
                    result.ElapsedSeconds = sw.Elapsed.TotalSeconds;
                    return result;
                }
                if (options.ExistingFileBehavior == ExistingFileBehavior.CreateCopy)
                {
                    outputMdPath = MakeUniqueFilePath(outputMdPath);
                    docBaseName = Path.GetFileNameWithoutExtension(outputMdPath);
                }
            }
        }

        result.OutputMarkdownPath = outputMdPath;

        try
        {
            var (payload, warningDetail) = await ExtractPayloadAsync(
                pdfPath, outputMdPath, docBaseName, options, zoteroMetadata, mergeSubfolder, previewOnly, onPageProgress, ct);

            result.PageCount = payload.PageCount;
            result.ImageCount = payload.ImageCount;
            result.TableCount = payload.TableCount;
            result.FormulaCount = payload.FormulaCount;
            result.AnnotationCount = payload.AnnotationCount;
            result.OcrPageCount = payload.OcrPageCount;
            result.UnreadablePageCount = payload.UnreadablePageCount;

            if (!string.IsNullOrWhiteSpace(warningDetail) && string.IsNullOrWhiteSpace(payload.BodyMarkdown))
            {
                result.Status = ConversionStatus.Warning;
                result.Detail = warningDetail;
                result.ElapsedSeconds = sw.Elapsed.TotalSeconds;
                return result;
            }

            if (previewOnly)
            {
                result.GeneratedMarkdownPreview = MarkdownAssembler.AssembleSingleDocument(payload, options);
                result.Status = ConversionStatus.Converted;
                result.ElapsedSeconds = sw.Elapsed.TotalSeconds;
                return result;
            }

            if (options.OutputLayout == OutputLayout.SplitByChapters)
            {
                var bookFolder = Path.Combine(Path.GetDirectoryName(outputMdPath)!, docBaseName);
                result.OutputMarkdownPath = MarkdownAssembler.WriteSplitByChapters(payload, bookFolder, docBaseName, options);
            }
            else
            {
                var finalMd = MarkdownAssembler.AssembleSingleDocument(payload, options);
                MarkdownAssembler.WriteAtomic(outputMdPath, finalMd);
            }

            result.Status = ConversionStatus.Converted;
            result.Detail = warningDetail ?? string.Empty;
        }
        catch (OperationCanceledException)
        {
            result.Status = ConversionStatus.Cancelled;
            result.Detail = "Interrompido";
        }
        catch (PdfDocumentEncryptedException)
        {
            result.Status = ConversionStatus.PasswordRequired;
            result.Detail = string.IsNullOrEmpty(options.Password)
                ? "Pede senha — clique duas vezes"
                : "Senha incorreta";
        }
        catch (UnauthorizedAccessException)
        {
            result.Status = ConversionStatus.Error;
            result.Detail = "Sem permissão de escrita no destino";
        }
        catch (Exception ex) when (ex is PdfDocumentFormatException || ex is InvalidOperationException || ex is ArgumentException)
        {
            result.Status = ConversionStatus.Error;
            result.Detail = "Arquivo PDF inválido ou danificado";
        }
        catch (Exception ex)
        {
            result.Status = ConversionStatus.Error;
            result.Detail = ex.Message.Length > 120 ? ex.Message[..120] + "..." : ex.Message;
        }

        result.ElapsedSeconds = sw.Elapsed.TotalSeconds;
        return result;
    }

    public async Task<(List<ConversionResult> Results, string? MergedFilePath)> ConvertAndMergeAsync(
        IReadOnlyList<(string PdfPath, DocumentMetadata? ZoteroMeta, string? Password)> items,
        string mergeOutputPath,
        ConversionOptions options,
        Action<int, ConversionResult>? onItemCompleted = null,
        Action<int, int, int>? onItemPageProgress = null,
        CancellationToken ct = default)
    {
        var results = new List<ConversionResult>();
        var payloads = new List<ConvertedDocumentPayload>();
        var mergeBaseName = Path.GetFileNameWithoutExtension(mergeOutputPath);

        for (int i = 0; i < items.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var item = items[i];
            var itemOpts = options.Clone();
            itemOpts.Password = item.Password ?? options.Password;

            var sw = Stopwatch.StartNew();
            var res = new ConversionResult
            {
                Timestamp = DateTime.Now,
                SourcePdfPath = item.PdfPath,
                OutputMarkdownPath = mergeOutputPath
            };

            try
            {
                var sub = $"{i + 1:00}";
                int itemIndex = i;
                var (payload, warn) = await ExtractPayloadAsync(
                    item.PdfPath, mergeOutputPath, mergeBaseName, itemOpts, item.ZoteroMeta, sub, previewOnly: false,
                    (cur, tot) => onItemPageProgress?.Invoke(itemIndex, cur, tot), ct);

                payloads.Add(payload);
                res.PageCount = payload.PageCount;
                res.ImageCount = payload.ImageCount;
                res.TableCount = payload.TableCount;
                res.FormulaCount = payload.FormulaCount;
                res.AnnotationCount = payload.AnnotationCount;
                res.OcrPageCount = payload.OcrPageCount;
                res.UnreadablePageCount = payload.UnreadablePageCount;
                res.Status = ConversionStatus.Converted;
                res.Detail = warn ?? "";
            }
            catch (OperationCanceledException)
            {
                res.Status = ConversionStatus.Cancelled;
                res.Detail = "Interrompido";
                results.Add(res);
                onItemCompleted?.Invoke(i, res);
                throw;
            }
            catch (PdfDocumentEncryptedException)
            {
                res.Status = ConversionStatus.PasswordRequired;
                res.Detail = string.IsNullOrEmpty(itemOpts.Password) ? "Pede senha — clique duas vezes" : "Senha incorreta";
            }
            catch (Exception ex)
            {
                res.Status = ConversionStatus.Error;
                res.Detail = ex is PdfDocumentFormatException ? "Arquivo PDF inválido ou danificado" : ex.Message;
            }

            res.ElapsedSeconds = sw.Elapsed.TotalSeconds;
            results.Add(res);
            onItemCompleted?.Invoke(i, res);
        }

        if (payloads.Count > 0)
        {
            var merged = MarkdownAssembler.AssembleMergedDocument(payloads, mergeBaseName, options);
            MarkdownAssembler.WriteAtomic(mergeOutputPath, merged);
            return (results, mergeOutputPath);
        }

        return (results, null);
    }

    private async Task<(ConvertedDocumentPayload Payload, string? Warning)> ExtractPayloadAsync(
        string pdfPath,
        string outputMdPath,
        string docBaseName,
        ConversionOptions options,
        DocumentMetadata? zoteroMetadata,
        string? mergeSubfolder,
        bool previewOnly,
        Action<int, int>? onPageProgress,
        CancellationToken ct)
    {
        var parseOpts = new ParsingOptions { Password = options.Password ?? string.Empty };
        using var doc = PdfDocument.Open(pdfPath, parseOpts);
        using var renderer = new PageRenderer(pdfPath, options.Password);

        bool detailed = options.Mode == ConversionMode.Detailed;
        double bodyFontSize = TextExtractor.ComputeBodyFontSize(doc);
        var (repeatedHeaders, printedPages) = TextExtractor.AnalyzeHeadersFootersAndPageNumbers(doc);
        var ignoredLogos = detailed ? GraphicsExtractor.FindRepeatedLogoSignatures(doc) : new HashSet<string>();

        if (!previewOnly && detailed && options.ExistingFileBehavior == ExistingFileBehavior.Overwrite && string.IsNullOrEmpty(mergeSubfolder))
        {
            GraphicsExtractor.CleanOldImagesForDocument(outputMdPath, pdfPath, docBaseName, options, zoteroMetadata?.CiteKey);
        }

        int imageCount = 0;
        int tableCount = 0;
        int formulaCount = 0;
        int ocrPageCount = 0;
        int unreadablePages = 0;
        bool ocrUnavailableWarned = false;
        int totalPages = previewOnly ? Math.Min(doc.NumberOfPages, 5) : doc.NumberOfPages;

        string firstPageText = string.Empty;
        string? largestFirstPageHeading = null;
        var bodySb = new StringBuilder();
        var footnoteCounter = 0;

        onPageProgress?.Invoke(0, totalPages);

        for (int p = 1; p <= totalPages; p++)
        {
            ct.ThrowIfCancellationRequested();
            onPageProgress?.Invoke(p, totalPages);

            try
            {
                var page = doc.GetPage(p);
                var letters = page.Letters;
                var words = page.GetWords().ToList();

            // Page marker
            if (options.MarkPages)
            {
                var printed = printedPages.TryGetValue(p, out var num) ? num : $"{p} do PDF";
                var anchorId = printed.Replace(" ", "-").ToLowerInvariant();
                var marker = options.ObsidianFormat
                    ? $"[p. {printed}] ^p-{anchorId}"
                    : $"[p. {printed}]";
                bodySb.AppendLine(marker);
                bodySb.AppendLine();
            }

            // Detect scanned / image-only page
            bool hasSelectableText = letters.Count >= 15;
            if (!hasSelectableText)
            {
                if (options.EnableOcr)
                {
                    var (ocrText, _, ocrAvail) = await renderer.RunOcrOnPageAsync(p, options.OcrLanguageTag, ct: ct);
                    if (!ocrAvail)
                    {
                        ocrUnavailableWarned = true;
                        unreadablePages++;
                    }
                    else if (!string.IsNullOrWhiteSpace(ocrText))
                    {
                        ocrPageCount++;
                        if (p == 1) firstPageText = ocrText;
                        AppendOcrText(bodySb, ocrText);
                    }
                    else
                    {
                        unreadablePages++;
                    }
                }
                else
                {
                    unreadablePages++;
                }
                continue;
            }

            // Detailed mode: extract tables, images, vector charts, hyperlinks
            var excludedRegions = new List<PdfRectangle>();
            var pageVisualBlocks = new List<(double TopY, string Markdown)>();

            var links = detailed ? GraphicsExtractor.ExtractHyperlinks(page) : null;

            if (detailed)
            {
                var tables = TableExtractor.ExtractTables(page, words);
                int tblIdx = 0;
                foreach (var tbl in tables)
                {
                    tblIdx++;
                    tableCount++;
                    excludedRegions.Add(tbl.Bounds);

                    var tSb = new StringBuilder();
                    if (tbl.HasRuledLines)
                    {
                        tSb.AppendLine(tbl.ToMarkdownTable());
                        if (options.BorderedTablesAsImage && !previewOnly)
                        {
                            var (pngPath, mdRef) = GraphicsExtractor.BuildImageTarget(
                                outputMdPath, pdfPath, docBaseName, p, "tabela", tblIdx, options, zoteroMetadata?.CiteKey, mergeSubfolder);
                            if (await renderer.CropRegionToPngAsync(p, tbl.Bounds.Left, tbl.Bounds.Bottom, tbl.Bounds.Right, tbl.Bounds.Top, page.Width, page.Height, pngPath, ct: ct))
                            {
                                imageCount++;
                                tSb.AppendLine();
                                tSb.AppendLine(mdRef);
                            }
                        }
                    }
                    else
                    {
                        // Borderless table: image + bulleted text list (and optional Vision AI markdown table)
                        if (!previewOnly)
                        {
                            var (pngPath, mdRef) = GraphicsExtractor.BuildImageTarget(
                                outputMdPath, pdfPath, docBaseName, p, "tabela", tblIdx, options, zoteroMetadata?.CiteKey, mergeSubfolder);
                            if (await renderer.CropRegionToPngAsync(p, tbl.Bounds.Left, tbl.Bounds.Bottom, tbl.Bounds.Right, tbl.Bounds.Top, page.Width, page.Height, pngPath, ct: ct))
                            {
                                imageCount++;
                                tSb.AppendLine(mdRef);
                                tSb.AppendLine();

                                if (options.EnableVisionAi)
                                {
                                    var aiTable = await VisionAiService.TranscribeImageAsync(
                                        pngPath, "Converta esta tabela para Markdown válido. Retorne apenas a tabela.", options, ct);
                                    if (!string.IsNullOrWhiteSpace(aiTable))
                                    {
                                        tSb.AppendLine(aiTable);
                                        tSb.AppendLine();
                                    }
                                }
                            }
                        }
                        tSb.AppendLine(tbl.ToBorderlessTextList());
                    }

                    pageVisualBlocks.Add((tbl.Bounds.Top, tSb.ToString().TrimEnd()));
                }

                // Embedded images
                var imgRects = GraphicsExtractor.DetectEmbeddedImages(page, ignoredLogos);
                int imgIdx = 0;
                foreach (var rect in imgRects)
                {
                    if (excludedRegions.Any(r => TableExtractor.Intersects(r, rect))) continue;
                    imgIdx++;
                    excludedRegions.Add(rect);
                    if (!previewOnly)
                    {
                        var (pngPath, mdRef) = GraphicsExtractor.BuildImageTarget(
                            outputMdPath, pdfPath, docBaseName, p, "imagem", imgIdx, options, zoteroMetadata?.CiteKey, mergeSubfolder);
                        if (await renderer.CropRegionToPngAsync(p, rect.Left, rect.Bottom, rect.Right, rect.Top, page.Width, page.Height, pngPath, ct: ct))
                        {
                            imageCount++;
                            pageVisualBlocks.Add((rect.Top, mdRef));
                        }
                    }
                }

                // Vector figures/charts
                var figRects = GraphicsExtractor.DetectVectorFigures(page, excludedRegions);
                int figIdx = 0;
                foreach (var rect in figRects)
                {
                    figIdx++;
                    excludedRegions.Add(rect);
                    if (!previewOnly)
                    {
                        var (pngPath, mdRef) = GraphicsExtractor.BuildImageTarget(
                            outputMdPath, pdfPath, docBaseName, p, "figura", figIdx, options, zoteroMetadata?.CiteKey, mergeSubfolder);
                        if (await renderer.CropRegionToPngAsync(p, rect.Left, rect.Bottom, rect.Right, rect.Top, page.Width, page.Height, pngPath, ct: ct))
                        {
                            imageCount++;
                            pageVisualBlocks.Add((rect.Top, mdRef));
                        }
                    }
                }
            }

            // Build text lines excluding extracted tables/figures
            var lines = TextExtractor.BuildVisualLines(letters, page.Width, excludedRegions);
            if (p == 1)
            {
                firstPageText = string.Join(Environment.NewLine, lines.Select(l => l.PlainText));
                largestFirstPageHeading = lines
                    .Where(l => l.PlainText.Trim().Length >= 5 && l.PlainText.Trim().Length <= 220)
                    .OrderByDescending(l => l.AvgFontSize)
                    .FirstOrDefault()?.PlainText.Trim();
            }

            // Interleave text lines and visual blocks by vertical position
            var emittedVisuals = new HashSet<int>();
            var paragraphSb = new StringBuilder();
            bool inCodeBlock = false;
            var codeSb = new StringBuilder();
            double? prevLineBottom = null;
            int formulaIdxOnPage = 0;

            void FlushParagraph()
            {
                if (paragraphSb.Length == 0) return;
                bodySb.AppendLine(MathExtractor.ProcessInlineMathAndEscapeDollars(paragraphSb.ToString().Trim()));
                bodySb.AppendLine();
                paragraphSb.Clear();
            }

            void FlushCode()
            {
                if (!inCodeBlock) return;
                bodySb.AppendLine("```");
                bodySb.AppendLine(codeSb.ToString().TrimEnd());
                bodySb.AppendLine("```");
                bodySb.AppendLine();
                codeSb.Clear();
                inCodeBlock = false;
            }

            foreach (var ln in lines)
            {
                // Emit any visual block above this line
                for (int vi = 0; vi < pageVisualBlocks.Count; vi++)
                {
                    if (!emittedVisuals.Contains(vi) && pageVisualBlocks[vi].TopY >= ln.Top)
                    {
                        FlushParagraph();
                        FlushCode();
                        bodySb.AppendLine(pageVisualBlocks[vi].Markdown);
                        bodySb.AppendLine();
                        emittedVisuals.Add(vi);
                    }
                }

                if (TextExtractor.IsRepeatedHeaderOrFooter(ln.PlainText, repeatedHeaders))
                    continue;

                // Display math formula
                if (MathExtractor.IsDisplayFormulaLine(ln.Letters, page.Width))
                {
                    FlushParagraph();
                    FlushCode();
                    formulaCount++;
                    formulaIdxOnPage++;
                    var latex = MathExtractor.ConvertDisplayLineToLatex(ln.Letters, bodyFontSize);

                    string? formulaImgRef = null;
                    if (detailed && !previewOnly)
                    {
                        var (pngPath, mdRef) = GraphicsExtractor.BuildImageTarget(
                            outputMdPath, pdfPath, docBaseName, p, "formula", formulaIdxOnPage, options, zoteroMetadata?.CiteKey, mergeSubfolder);
                        if (await renderer.CropRegionToPngAsync(p, ln.Left - 4, ln.Bottom - 4, ln.Right + 4, ln.Top + 4, page.Width, page.Height, pngPath, ct: ct))
                        {
                            imageCount++;
                            formulaImgRef = mdRef;
                            if (options.EnableVisionAi)
                            {
                                var aiLatex = await VisionAiService.TranscribeImageAsync(
                                    pngPath, "Transcreva esta equação em LaTeX puro (sem $$). Retorne apenas o código LaTeX.", options, ct);
                                if (!string.IsNullOrWhiteSpace(aiLatex))
                                    latex = aiLatex.Trim('$', ' ', '\n', '\r');
                            }
                        }
                    }

                    bodySb.AppendLine("$$");
                    bodySb.AppendLine(latex);
                    bodySb.AppendLine("$$");
                    if (!string.IsNullOrEmpty(formulaImgRef))
                    {
                        bodySb.AppendLine();
                        bodySb.AppendLine(formulaImgRef);
                    }
                    bodySb.AppendLine();
                    prevLineBottom = ln.Bottom;
                    continue;
                }

                // Monospace code block
                if (ln.IsMonospace && ln.PlainText.Trim().Length > 0)
                {
                    FlushParagraph();
                    inCodeBlock = true;
                    codeSb.AppendLine(ln.PlainText);
                    prevLineBottom = ln.Bottom;
                    continue;
                }
                else
                {
                    FlushCode();
                }

                // Footnote line at bottom of page (smaller font, starts with digit)
                if (ln.Bottom < page.Height * 0.22 && ln.AvgFontSize < bodyFontSize * 0.88 &&
                    System.Text.RegularExpressions.Regex.IsMatch(ln.PlainText.Trim(), @"^\d{1,3}\s+\S"))
                {
                    FlushParagraph();
                    footnoteCounter++;
                    var noteText = System.Text.RegularExpressions.Regex.Replace(ln.PlainText.Trim(), @"^\d{1,3}\s+", "");
                    if (detailed)
                        bodySb.AppendLine($"[^{footnoteCounter}]: {MathExtractor.ProcessInlineMathAndEscapeDollars(noteText)}");
                    else
                        bodySb.AppendLine($"> [{footnoteCounter}] {MathExtractor.ProcessInlineMathAndEscapeDollars(noteText)}");
                    bodySb.AppendLine();
                    prevLineBottom = ln.Bottom;
                    continue;
                }

                // Heading
                int headingLevel = TextExtractor.DetectHeadingLevel(ln, bodyFontSize);
                if (headingLevel > 0)
                {
                    FlushParagraph();
                    var hText = MathExtractor.ProcessInlineMathAndEscapeDollars(ln.PlainText.Trim());
                    bodySb.AppendLine($"{new string('#', headingLevel)} {hText}");
                    bodySb.AppendLine();
                    prevLineBottom = ln.Bottom;
                    continue;
                }

                // TOC line
                if (TextExtractor.IsTocLine(ln.PlainText))
                {
                    FlushParagraph();
                    bodySb.AppendLine($"- {ln.PlainText.Trim()}");
                    prevLineBottom = ln.Bottom;
                    continue;
                }

                var formatted = TextExtractor.ReconstructLineText(ln.Letters, ln.AvgFontSize, detailed, links, bodyFontSize);

                // List item
                if (TextExtractor.TryFormatListLine(formatted, out var listItem))
                {
                    FlushParagraph();
                    bodySb.AppendLine(MathExtractor.ProcessInlineMathAndEscapeDollars(listItem));
                    prevLineBottom = ln.Bottom;
                    continue;
                }

                // Paragraph break detection (large vertical gap)
                if (prevLineBottom.HasValue && (prevLineBottom.Value - ln.Top) > bodyFontSize * 1.15)
                {
                    FlushParagraph();
                }

                // Join into current paragraph with hyphenation handling
                var joined = TextExtractor.JoinHyphenated(paragraphSb.ToString(), formatted);
                paragraphSb.Clear();
                paragraphSb.Append(joined);
                prevLineBottom = ln.Bottom;
            }

            FlushParagraph();
            FlushCode();

            // Emit remaining visuals on page
            for (int vi = 0; vi < pageVisualBlocks.Count; vi++)
            {
                if (!emittedVisuals.Contains(vi))
                {
                    bodySb.AppendLine(pageVisualBlocks[vi].Markdown);
                    bodySb.AppendLine();
                }
            }
            }
            catch (OutOfMemoryException)
            {
                // Recover gracefully on memory-heavy page without aborting the entire PDF
                renderer.ReleaseCurrentPage();
                GC.Collect(GC.MaxGeneration, GCCollectionMode.Optimized, blocking: false);
                unreadablePages++;
            }
            finally
            {
                renderer.ReleaseCurrentPage();
            }
        }

        // Metadata extraction & optional CrossRef enrichment
        var metadata = FrontMatterBuilder.ExtractMetadata(doc, pdfPath, firstPageText, largestFirstPageHeading, zoteroMetadata);
        if (options.EnableCrossRefLookup && !string.IsNullOrWhiteSpace(metadata.Doi) && !metadata.FromZotero)
        {
            await CrossRefService.EnrichMetadataByDoiAsync(metadata, ct);
        }

        // Annotations (PDF + Zotero)
        int annotationCount = 0;
        if (options.ExtractAnnotations)
        {
            var pdfAnns = AnnotationExtractor.ExtractFromPdf(doc, printedPages);
            var combined = new List<DocumentAnnotation>();
            combined.AddRange(metadata.ZoteroAnnotations);
            combined.AddRange(pdfAnns);
            annotationCount = combined.Count;
            if (combined.Count > 0)
            {
                bodySb.Append(AnnotationExtractor.FormatAnnotationsSection(combined, options.ObsidianFormat));
            }
        }

        string? warning = null;
        if (unreadablePages == totalPages)
        {
            warning = ocrUnavailableWarned
                ? "Sem texto — OCR indisponível no Windows"
                : options.EnableOcr
                    ? "Só imagens (digitalizado?)"
                    : "Sem texto (ative o OCR)";
        }

        var payload = new ConvertedDocumentPayload
        {
            SourcePdfPath = pdfPath,
            Metadata = metadata,
            BodyMarkdown = bodySb.ToString(),
            PageCount = doc.NumberOfPages,
            ImageCount = imageCount,
            TableCount = tableCount,
            FormulaCount = formulaCount,
            AnnotationCount = annotationCount,
            OcrPageCount = ocrPageCount,
            UnreadablePageCount = unreadablePages
        };

        return (payload, warning);
    }

    private static void AppendOcrText(StringBuilder sb, string ocrText)
    {
        var lines = ocrText.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);
        var para = new StringBuilder();
        foreach (var raw in lines)
        {
            var line = raw.Trim();
            if (string.IsNullOrEmpty(line))
            {
                if (para.Length > 0)
                {
                    sb.AppendLine(para.ToString().Trim());
                    sb.AppendLine();
                    para.Clear();
                }
                continue;
            }
            var joined = TextExtractor.JoinHyphenated(para.ToString(), line);
            para.Clear();
            para.Append(joined);
        }
        if (para.Length > 0)
        {
            sb.AppendLine(para.ToString().Trim());
            sb.AppendLine();
        }
    }

    public static string ResolveOutputMarkdownPath(string pdfPath, ConversionOptions options, DocumentMetadata? zoteroMeta = null)
    {
        var baseName = ZoteroService.BuildCustomFileName(pdfPath, zoteroMeta, options.ZoteroNamingPattern);
        var mdFileName = $"{baseName}.md";

        if (options.DestinationMode == DestinationMode.CustomFolder && !string.IsNullOrWhiteSpace(options.CustomDestinationFolder))
        {
            var targetDir = options.CustomDestinationFolder;
            if (options.PreserveSubfolderStructure && !string.IsNullOrWhiteSpace(options.BaseInputFolder))
            {
                var pdfDir = Path.GetDirectoryName(Path.GetFullPath(pdfPath)) ?? "";
                var baseDir = Path.GetFullPath(options.BaseInputFolder);
                if (pdfDir.StartsWith(baseDir, StringComparison.OrdinalIgnoreCase))
                {
                    var rel = Path.GetRelativePath(baseDir, pdfDir);
                    if (!string.IsNullOrEmpty(rel) && rel != ".")
                        targetDir = Path.Combine(targetDir, rel);
                }
            }
            return Path.Combine(targetDir, mdFileName);
        }

        var origDir = Path.GetDirectoryName(Path.GetFullPath(pdfPath)) ?? ".";
        return Path.Combine(origDir, mdFileName);
    }

    public static string MakeUniqueFilePath(string path)
    {
        if (!File.Exists(path)) return path;
        var dir = Path.GetDirectoryName(path) ?? ".";
        var stem = Path.GetFileNameWithoutExtension(path);
        var ext = Path.GetExtension(path);
        int i = 2;
        while (true)
        {
            var candidate = Path.Combine(dir, $"{stem} ({i}){ext}");
            if (!File.Exists(candidate)) return candidate;
            i++;
        }
    }
}
