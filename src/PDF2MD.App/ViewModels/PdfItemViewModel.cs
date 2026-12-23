using System.IO;
using PDF2MD.Core.Models;

namespace PDF2MD.App.ViewModels;

public sealed class PdfItemViewModel : ViewModelBase
{
    private ConversionStatus _status = ConversionStatus.Queued;
    private string _statusText = "Na fila";
    private string _outputMarkdownPath = string.Empty;
    private ConversionResult? _lastResult;
    private double _progressPercent;

    public string PdfPath { get; }
    public string FileName => Path.GetFileName(PdfPath);
    public string FolderPath => Path.GetDirectoryName(PdfPath) ?? string.Empty;
    public DocumentMetadata? ZoteroMetadata { get; set; }
    public string? Password { get; set; }
    public string? BaseInputFolder { get; set; }

    public PdfItemViewModel(string pdfPath, DocumentMetadata? zoteroMeta = null, string? baseInputFolder = null)
    {
        PdfPath = Path.GetFullPath(pdfPath);
        ZoteroMetadata = zoteroMeta;
        BaseInputFolder = baseInputFolder;
    }

    public ConversionStatus Status
    {
        get => _status;
        set
        {
            if (SetProperty(ref _status, value))
            {
                OnPropertyChanged(nameof(StatusIcon));
                OnPropertyChanged(nameof(IsPasswordRequired));
                OnPropertyChanged(nameof(IsConverted));
                OnPropertyChanged(nameof(IsConverting));
            }
        }
    }

    public string StatusText
    {
        get => _statusText;
        set => SetProperty(ref _statusText, value);
    }

    public string OutputMarkdownPath
    {
        get => _outputMarkdownPath;
        set
        {
            if (SetProperty(ref _outputMarkdownPath, value))
                OnPropertyChanged(nameof(ToolTipText));
        }
    }

    public ConversionResult? LastResult
    {
        get => _lastResult;
        set => SetProperty(ref _lastResult, value);
    }

    public double ProgressPercent
    {
        get => _progressPercent;
        set => SetProperty(ref _progressPercent, value);
    }

    public bool IsConverting => Status == ConversionStatus.Converting;
    public bool IsPasswordRequired => Status == ConversionStatus.PasswordRequired;
    public bool IsConverted => Status == ConversionStatus.Converted && !string.IsNullOrWhiteSpace(OutputMarkdownPath);

    public void ReportPageProgress(int currentPage, int totalPages)
    {
        if (totalPages <= 0)
        {
            ProgressPercent = 0;
            StatusText = "Convertendo...";
            return;
        }
        double pct = Math.Clamp((double)currentPage / totalPages * 100.0, 0, 100);
        ProgressPercent = pct;
        StatusText = $"Convertendo... {(int)Math.Round(pct)}% (pág. {currentPage}/{totalPages})";
    }

    public string StatusIcon => Status switch
    {
        ConversionStatus.Converted => "✓",
        ConversionStatus.Converting => "⟳",
        ConversionStatus.Warning => "⚠",
        ConversionStatus.PasswordRequired => "🔒",
        ConversionStatus.Error => "✕",
        ConversionStatus.Skipped => "↷",
        ConversionStatus.Cancelled => "■",
        _ => "•"
    };

    public string ToolTipText
    {
        get
        {
            var lines = new List<string> { $"PDF: {PdfPath}", $"Status: {StatusText}" };
            if (!string.IsNullOrWhiteSpace(OutputMarkdownPath))
                lines.Add($"Markdown: {OutputMarkdownPath}");
            if (ZoteroMetadata?.FromZotero == true)
                lines.Add($"Zotero: {ZoteroMetadata.Title} ({ZoteroMetadata.CiteKey})");
            return string.Join(Environment.NewLine, lines);
        }
    }

    public void ApplyResult(ConversionResult result)
    {
        LastResult = result;
        Status = result.Status;
        ProgressPercent = result.Status is ConversionStatus.Converted or ConversionStatus.Skipped ? 100 : 0;
        StatusText = result.DisplaySummary;
        OutputMarkdownPath = result.OutputMarkdownPath;
        OnPropertyChanged(nameof(ToolTipText));
    }
}
