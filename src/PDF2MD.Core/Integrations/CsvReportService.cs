using System.Globalization;
using System.Text;
using PDF2MD.Core.Models;

namespace PDF2MD.Core.Integrations;

public static class CsvReportService
{
    private const string Header =
        "Data e hora;Arquivo PDF;Pasta do PDF;Situação;Detalhe;Arquivo .md;Páginas;Imagens;Tabelas;Fórmulas;Anotações;Páginas OCR;Páginas ilegíveis;Tempo (s)";

    public static string GetDefaultReportsDirectory()
    {
        var docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        var dir = Path.Combine(docs, "PDF2MD", "Relatórios");
        Directory.CreateDirectory(dir);
        return dir;
    }

    public static string WriteBatchReport(IReadOnlyList<ConversionResult> results, string? explicitPath = null, int retentionDays = 30)
    {
        var dir = string.IsNullOrWhiteSpace(explicitPath)
            ? GetDefaultReportsDirectory()
            : Path.GetDirectoryName(Path.GetFullPath(explicitPath)) ?? GetDefaultReportsDirectory();
        Directory.CreateDirectory(dir);

        if (string.IsNullOrWhiteSpace(explicitPath) && retentionDays > 0)
            CleanupOldReports(dir, retentionDays);

        var path = string.IsNullOrWhiteSpace(explicitPath)
            ? Path.Combine(dir, $"relatorio-{DateTime.Now:yyyy-MM-dd_HH-mm-ss}.csv")
            : explicitPath;

        var sb = new StringBuilder();
        sb.AppendLine(Header);
        foreach (var r in results)
            sb.AppendLine(FormatRow(r));

        WriteWithLockFallback(path, sb.ToString(), append: false);
        return path;
    }

    public static string AppendWatchReport(ConversionResult result, int retentionDays = 30)
    {
        var dir = GetDefaultReportsDirectory();
        if (retentionDays > 0) CleanupOldReports(dir, retentionDays);

        var path = Path.Combine(dir, $"pasta-vigiada-{DateTime.Now:yyyy-MM-dd}.csv");
        var needsHeader = !File.Exists(path);
        var content = (needsHeader ? Header + Environment.NewLine : "") + FormatRow(result) + Environment.NewLine;

        return WriteWithLockFallback(path, content, append: !needsHeader);
    }

    private static string WriteWithLockFallback(string path, string content, bool append)
    {
        var enc = new UTF8Encoding(encoderShouldEmitUTF8Identifier: true); // UTF-8 BOM for PT-BR Excel
        try
        {
            if (append) File.AppendAllText(path, content, enc);
            else File.WriteAllText(path, content, enc);
            return path;
        }
        catch (IOException)
        {
            // If file is open in Excel, write to a new timestamped file
            var dir = Path.GetDirectoryName(path) ?? ".";
            var stem = Path.GetFileNameWithoutExtension(path);
            var fallback = Path.Combine(dir, $"{stem}-{DateTime.Now:HHmmss}.csv");
            var fullContent = append && !content.StartsWith(Header) ? Header + Environment.NewLine + content : content;
            File.WriteAllText(fallback, fullContent, enc);
            return fallback;
        }
    }

    public static void CleanupOldReports(string reportsDir, int retentionDays)
    {
        if (retentionDays <= 0 || !Directory.Exists(reportsDir)) return;
        var cutoff = DateTime.Now.AddDays(-retentionDays);
        foreach (var file in Directory.EnumerateFiles(reportsDir, "*.csv"))
        {
            try
            {
                if (File.GetLastWriteTime(file) < cutoff)
                    File.Delete(file);
            }
            catch { }
        }
    }

    private static string FormatRow(ConversionResult r)
    {
        var ptBr = CultureInfo.GetCultureInfo("pt-BR");
        var cols = new[]
        {
            r.Timestamp.ToString("yyyy-MM-dd HH:mm:ss"),
            Path.GetFileName(r.SourcePdfPath),
            Path.GetDirectoryName(r.SourcePdfPath) ?? "",
            r.StatusLabel,
            r.Detail,
            r.OutputMarkdownPath,
            r.PageCount.ToString(),
            r.ImageCount.ToString(),
            r.TableCount.ToString(),
            r.FormulaCount.ToString(),
            r.AnnotationCount.ToString(),
            r.OcrPageCount.ToString(),
            r.UnreadablePageCount.ToString(),
            r.ElapsedSeconds.ToString("0.00", ptBr)
        };
        return string.Join(";", cols.Select(EscapeCsv));
    }

    private static string EscapeCsv(string? val)
    {
        val ??= string.Empty;
        if (val.Contains(';') || val.Contains('"') || val.Contains('\n') || val.Contains('\r'))
            return $"\"{val.Replace("\"", "\"\"")}\"";
        return val;
    }
}
