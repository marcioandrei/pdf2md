using System.Windows;
using PDF2MD.App.Services;
using PDF2MD.App.Views;
using PDF2MD.Core.Integrations;

namespace PDF2MD.App;

public partial class App : System.Windows.Application
{
    private readonly bool _startInTray;
    private readonly bool _fromShell;
    private readonly List<string> _incomingPaths;
    private readonly string? _captureDocsDir;
    private CancellationTokenSource? _pipeCts;
    private MainWindow? _mainWindow;

    public App() : this(false, false, new List<string>()) { }

    public App(string captureDocsDir) : this(false, false, new List<string>())
    {
        _captureDocsDir = captureDocsDir;
    }

    public App(bool startInTray, bool fromShell, List<string> incomingPaths)
    {
        _startInTray = startInTray;
        _fromShell = fromShell;
        _incomingPaths = incomingPaths;
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        DispatcherUnhandledException += (_, ex) =>
        {
            System.Windows.MessageBox.Show(
                $"Ocorreu um erro inesperado:\n\n{ex.Exception.Message}",
                "PDF2MD — Erro",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            ex.Handled = true;
        };

        if (!string.IsNullOrWhiteSpace(_captureDocsDir))
        {
            var demoConfig = new Core.Models.AppConfig
            {
                DarkTheme = false,
                Mode = Core.Models.ConversionMode.Detailed,
                EnableOcr = true,
                OcrLanguageTag = "pt-BR",
                MarkPages = true,
                IncludeFrontMatter = true,
                ExtractAnnotations = true,
                ObsidianFormat = true,
                ObsidianUseUniquePrefix = true,
                ObsidianAttachmentsFolder = @"D:\CofreObsidian\Anexos",
                CustomDestinationFolder = @"D:\CofreObsidian\Leituras",
                WatchFolder = @"C:\Users\Pesquisador\Downloads",
                EnableCrossRefLookup = true,
                EnableVisionAi = true,
                VisionAiModel = "qwen3-vl:8b"
            };
            ThemeService.ApplyTheme(false);
            var win = new MainWindow(demoConfig, startedInTray: false);
            MainWindow = win;
            win.Loaded += async (_, _) =>
            {
                await win.CaptureDocumentationScreenshotsAsync(_captureDocsDir);
                Shutdown(0);
            };
            win.Show();
            return;
        }

        var config = ConfigService.Load();
        ThemeService.ApplyTheme(config.DarkTheme);

        _mainWindow = new MainWindow(config, _startInTray);
        MainWindow = _mainWindow;

        _pipeCts = new CancellationTokenSource();
        ShellIntegrationService.StartPipeServer(payload =>
        {
            Dispatcher.Invoke(() => _mainWindow.HandleSingleInstancePayload(payload));
        }, _pipeCts.Token);

        if (!_startInTray)
            _mainWindow.Show();

        if (_incomingPaths.Count > 0)
        {
            _mainWindow.HandleSingleInstancePayload(new SingleInstancePayload
            {
                ShowWindow = !_startInTray,
                AutoConvert = _fromShell,
                Paths = _incomingPaths
            });
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _pipeCts?.Cancel();
        _pipeCts?.Dispose();
        base.OnExit(e);
    }
}
