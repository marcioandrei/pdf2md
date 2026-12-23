using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using PDF2MD.App.Services;
using PDF2MD.App.ViewModels;
using PDF2MD.Core.Conversion;
using PDF2MD.Core.Integrations;
using PDF2MD.Core.Models;

namespace PDF2MD.App.Views;

public partial class MainWindow : Window
{
    private readonly AppConfig _config;
    private readonly ObservableCollection<PdfItemViewModel> _items = new();
    private readonly ICollectionView _itemsView;
    private readonly PdfConverter _converter = new();
    private readonly FolderWatcherService _watcher = new();
    private System.Windows.Forms.NotifyIcon? _trayIcon;

    private CancellationTokenSource? _batchCts;
    private bool _isConverting;
    private bool _isLoadingUi = true;
    private bool _isExiting;
    private string? _lastReportPath;

    public MainWindow(AppConfig config, bool startedInTray)
    {
        InitializeComponent();
        _config = config;

        SourceInitialized += (_, _) => ThemeService.ApplyWindowTitleBar(this, _config.DarkTheme);
        Closing += MainWindow_Closing;
        StateChanged += MainWindow_StateChanged;

        _itemsView = CollectionViewSource.GetDefaultView(_items);
        _itemsView.Filter = FilterPredicate;
        PdfGrid.ItemsSource = _itemsView;
        _items.CollectionChanged += (_, _) => UpdateListCounters();

        InitOcrLanguages();
        InitPresets();
        LoadConfigIntoUi();
        UpdateShellMenuButtonText();
        SetupTrayIcon();

        _watcher.PdfReadyForConversion += OnWatcherPdfReady;
        if (_config.WatchEnabled && Directory.Exists(_config.WatchFolder))
        {
            StartWatcherAndCatchUp();
        }

        if (startedInTray && _config.WatchEnabled)
        {
            Hide();
        }

        // Auto-start local Ollama in background and populate detected models
        Loaded += (_, _) => _ = InitializeOllamaOnStartupAsync();
    }

    private async Task InitializeOllamaOnStartupAsync()
    {
        if (!VisionAiService.IsLocalOllamaEndpoint(_config.VisionAiEndpoint))
            return;

        var (running, msg) = await VisionAiService.EnsureOllamaRunningAsync(_config.VisionAiEndpoint);
        if (running)
        {
            var models = await VisionAiService.ListOllamaModelsAsync(_config.VisionAiEndpoint);
            Dispatcher.Invoke(() =>
            {
                PopulateVisionModels(models);
                VisionStatusText.Text = $"✓ {msg} ({models.Count} modelo(s) disponível(is)).";
                VisionStatusText.SetResourceReference(TextBlock.ForegroundProperty, "SuccessForegroundBrush");
            });
        }
        else
        {
            Dispatcher.Invoke(() =>
            {
                VisionStatusText.Text = msg;
                VisionStatusText.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
            });
        }
    }

    private void PopulateVisionModels(List<string> models)
    {
        var current = VisionModelCombo.Text;
        _isLoadingUi = true;
        try
        {
            VisionModelCombo.ItemsSource = models;
            if (!string.IsNullOrWhiteSpace(current))
                VisionModelCombo.Text = current;
            else if (models.Count > 0)
                VisionModelCombo.Text = models[0];
        }
        finally
        {
            _isLoadingUi = false;
        }
    }

    private async void DetectOllamaModels_Click(object sender, RoutedEventArgs e)
    {
        SaveUiToConfig();
        DetectOllamaBtn.IsEnabled = false;
        VisionStatusText.Text = "Verificando Ollama e listando modelos...";
        VisionStatusText.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");

        try
        {
            var (running, msg) = await VisionAiService.EnsureOllamaRunningAsync(_config.VisionAiEndpoint);
            if (!running)
            {
                VisionStatusText.Text = $"✕ {msg}";
                VisionStatusText.SetResourceReference(TextBlock.ForegroundProperty, "ErrorForegroundBrush");
                return;
            }

            var models = await VisionAiService.ListOllamaModelsAsync(_config.VisionAiEndpoint);
            PopulateVisionModels(models);
            VisionStatusText.Text = models.Count > 0
                ? $"✓ {models.Count} modelo(s) detectado(s) no Ollama."
                : "Ollama ativo, mas nenhum modelo instalado.";
            VisionStatusText.SetResourceReference(TextBlock.ForegroundProperty,
                models.Count > 0 ? "SuccessForegroundBrush" : "WarningForegroundBrush");
        }
        finally
        {
            DetectOllamaBtn.IsEnabled = true;
        }
    }

    private async void TestVisionConnection_Click(object sender, RoutedEventArgs e)
    {
        SaveUiToConfig();
        TestVisionBtn.IsEnabled = false;
        VisionStatusText.Text = $"Testando conexão com '{_config.VisionAiModel}' (pode levar alguns segundos na 1ª carga)...";
        VisionStatusText.SetResourceReference(TextBlock.ForegroundProperty, "InfoForegroundBrush");

        try
        {
            var (ok, msg) = await VisionAiService.TestConnectionAsync(_config.ToConversionOptions());
            VisionStatusText.Text = ok ? $"✓ {msg}" : $"✕ {msg}";
            VisionStatusText.SetResourceReference(TextBlock.ForegroundProperty,
                ok ? "SuccessForegroundBrush" : "ErrorForegroundBrush");
        }
        finally
        {
            TestVisionBtn.IsEnabled = true;
        }
    }

    private void InitOcrLanguages()
    {
        var langs = PageRenderer.GetInstalledOcrLanguages();
        OcrLangCombo.ItemsSource = langs;
        var selected = langs.FirstOrDefault(l => l.Tag.Equals(_config.OcrLanguageTag, StringComparison.OrdinalIgnoreCase))
                    ?? langs.FirstOrDefault();
        OcrLangCombo.SelectedItem = selected;
    }

    private void InitPresets()
    {
        var all = new List<ConversionPreset>();
        all.AddRange(ConversionPreset.GetBuiltInPresets());
        all.AddRange(_config.CustomPresets);
        PresetCombo.ItemsSource = all;
        DeletePresetBtn.IsEnabled = false;
    }

    private void LoadConfigIntoUi()
    {
        _isLoadingUi = true;
        try
        {
            ThemeToggleBtn.Content = _config.DarkTheme ? "Modo Claro" : "Modo Escuro";
            ModeFastRadio.IsChecked = _config.Mode == ConversionMode.Fast;
            ModeDetailedRadio.IsChecked = _config.Mode == ConversionMode.Detailed;

            OcrCheck.IsChecked = _config.EnableOcr;
            MarkPagesCheck.IsChecked = _config.MarkPages;
            FrontMatterCheck.IsChecked = _config.IncludeFrontMatter;
            AnnotationsCheck.IsChecked = _config.ExtractAnnotations;
            TablesAsImageCheck.IsChecked = _config.BorderedTablesAsImage;
            TablesAsImageCheck.IsEnabled = _config.Mode == ConversionMode.Detailed;

            DestSameRadio.IsChecked = _config.DestinationMode == DestinationMode.SameAsPdf;
            DestCustomRadio.IsChecked = _config.DestinationMode == DestinationMode.CustomFolder;
            CustomDestBox.Text = _config.CustomDestinationFolder;
            PreserveSubfoldersCheck.IsChecked = _config.PreserveSubfolderStructure;

            SelectComboByTag(OutputLayoutCombo, _config.OutputLayout.ToString());
            SelectComboByTag(ExistingBehaviorCombo, _config.ExistingFileBehavior.ToString());

            ObsidianCheck.IsChecked = _config.ObsidianFormat;
            ObsidianUniquePrefixCheck.IsChecked = _config.ObsidianUseUniquePrefix;
            ObsidianAttachmentsBox.Text = string.IsNullOrWhiteSpace(_config.ObsidianAttachmentsFolder)
                ? "(pasta nome_imagens ao lado de cada .md)"
                : _config.ObsidianAttachmentsFolder;

            SelectComboByTag(ZoteroNamingCombo, _config.ZoteroNamingPattern.ToString());

            WatchEnabledCheck.IsChecked = _config.WatchEnabled;
            WatchFolderBox.Text = string.IsNullOrWhiteSpace(_config.WatchFolder) ? "(nenhuma selecionada)" : _config.WatchFolder;
            WatchSubfoldersCheck.IsChecked = _config.WatchIncludeSubfolders;
            StartWithWindowsCheck.IsChecked = _config.StartWithWindows && _config.WatchEnabled;
            StartWithWindowsCheck.IsEnabled = _config.WatchEnabled;
            RetentionDaysBox.Text = _config.ReportRetentionDays.ToString();

            CrossRefCheck.IsChecked = _config.EnableCrossRefLookup;
            VisionAiCheck.IsChecked = _config.EnableVisionAi;
            VisionEndpointBox.Text = _config.VisionAiEndpoint;
            VisionModelCombo.Text = _config.VisionAiModel;
            VisionApiKeyBox.Text = _config.VisionAiApiKey;

            UpdateConvertButtonLabel();
        }
        finally
        {
            _isLoadingUi = false;
        }
    }

    private void SaveUiToConfig()
    {
        if (_isLoadingUi || _config == null || ModeFastRadio == null || VisionApiKeyBox == null) return;

        _config.Mode = ModeFastRadio.IsChecked == true ? ConversionMode.Fast : ConversionMode.Detailed;
        _config.EnableOcr = OcrCheck.IsChecked == true;
        if (OcrLangCombo.SelectedItem is OcrLanguageInfo lang)
            _config.OcrLanguageTag = lang.Tag;
        _config.MarkPages = MarkPagesCheck.IsChecked == true;
        _config.IncludeFrontMatter = FrontMatterCheck.IsChecked == true;
        _config.ExtractAnnotations = AnnotationsCheck.IsChecked == true;
        _config.BorderedTablesAsImage = TablesAsImageCheck.IsChecked == true;

        _config.DestinationMode = DestCustomRadio.IsChecked == true ? DestinationMode.CustomFolder : DestinationMode.SameAsPdf;
        _config.PreserveSubfolderStructure = PreserveSubfoldersCheck.IsChecked == true;

        if (OutputLayoutCombo.SelectedItem is ComboBoxItem lay && Enum.TryParse<OutputLayout>(lay.Tag?.ToString(), out var ol))
            _config.OutputLayout = ol;
        if (ExistingBehaviorCombo.SelectedItem is ComboBoxItem ex && Enum.TryParse<ExistingFileBehavior>(ex.Tag?.ToString(), out var eb))
            _config.ExistingFileBehavior = eb;

        _config.ObsidianFormat = ObsidianCheck.IsChecked == true;
        _config.ObsidianUseUniquePrefix = ObsidianUniquePrefixCheck.IsChecked == true;

        if (ZoteroNamingCombo.SelectedItem is ComboBoxItem zn && Enum.TryParse<ZoteroNamingPattern>(zn.Tag?.ToString(), out var znp))
            _config.ZoteroNamingPattern = znp;

        if (int.TryParse(RetentionDaysBox.Text, out var days) && days >= 0)
            _config.ReportRetentionDays = days;

        _config.EnableCrossRefLookup = CrossRefCheck.IsChecked == true;
        _config.EnableVisionAi = VisionAiCheck.IsChecked == true;
        _config.VisionAiEndpoint = VisionEndpointBox.Text.Trim();
        _config.VisionAiModel = VisionModelCombo.Text.Trim();
        _config.VisionAiApiKey = VisionApiKeyBox.Text.Trim();

        TablesAsImageCheck.IsEnabled = _config.Mode == ConversionMode.Detailed;
        ConfigService.Save(_config);
    }

    private static void SelectComboByTag(System.Windows.Controls.ComboBox combo, string tag)
    {
        foreach (ComboBoxItem item in combo.Items)
        {
            if (string.Equals(item.Tag?.ToString(), tag, StringComparison.OrdinalIgnoreCase))
            {
                combo.SelectedItem = item;
                return;
            }
        }
        if (combo.Items.Count > 0) combo.SelectedIndex = 0;
    }

    // ==================== HEADER & THEME ====================

    private void ThemeToggleBtn_Click(object sender, RoutedEventArgs e)
    {
        _config.DarkTheme = !_config.DarkTheme;
        ThemeService.ApplyTheme(_config.DarkTheme);
        ThemeToggleBtn.Content = _config.DarkTheme ? "Modo Claro" : "Modo Escuro";
        ConfigService.Save(_config);
    }

    private void AboutBtn_Click(object sender, RoutedEventArgs e)
    {
        var win = new AboutWindow { Owner = this };
        win.ShowDialog();
    }

    private void UpdateShellMenuButtonText()
    {
        var state = ShellIntegrationService.GetContextMenuState();
        ShellMenuBtn.Content = state switch
        {
            ContextMenuState.NotRegistered => "Adicionar ao menu Windows",
            ContextMenuState.RegisteredCurrentPath => "Remover do menu Windows",
            ContextMenuState.RegisteredDifferentPath => "Atualizar menu Windows",
            _ => "Menu do Windows"
        };
    }

    private void ShellMenuBtn_Click(object sender, RoutedEventArgs e)
    {
        var state = ShellIntegrationService.GetContextMenuState();
        if (state == ContextMenuState.RegisteredCurrentPath)
        {
            ShellIntegrationService.UnregisterContextMenu();
            StatusSummaryText.Text = "Removido do menu do botão direito do Windows.";
        }
        else
        {
            ShellIntegrationService.RegisterContextMenu();
            StatusSummaryText.Text = "Adicionado ao menu do botão direito do Windows (no Win 11, em 'Mostrar mais opções').";
        }
        UpdateShellMenuButtonText();
    }

    private void OpenReportsFolder_Click(object sender, RoutedEventArgs e)
    {
        var dir = CsvReportService.GetDefaultReportsDirectory();
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{dir}\"") { UseShellExecute = true });
    }

    private void OpenReportsFolder_RightClick(object sender, MouseButtonEventArgs e) => OpenReportsFolder_Click(sender, e);

    private void OpenLastReport_Click(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(_lastReportPath) && File.Exists(_lastReportPath))
            Process.Start(new ProcessStartInfo(_lastReportPath) { UseShellExecute = true });
    }

    // ==================== PRESETS & TABS ====================

    private void ConfigTab_Changed(object sender, RoutedEventArgs e)
    {
        if (PanelConv == null) return;
        PanelConv.Visibility = TabConv.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PanelDest.Visibility = TabDest.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PanelObsZot.Visibility = TabObsZot.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PanelWatch.Visibility = TabWatch.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PanelExtras.Visibility = TabExtras.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
    }

    private void PresetCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isLoadingUi || PresetCombo.SelectedItem is not ConversionPreset preset) return;
        var opts = _config.ToConversionOptions();
        preset.ApplyTo(opts);
        _config.UpdateFrom(opts);
        ConfigService.Save(_config);
        LoadConfigIntoUi();
        DeletePresetBtn.IsEnabled = !preset.IsBuiltIn;
        StatusSummaryText.Text = $"Perfil aplicado: {preset.Name}";
    }

    private void SavePreset_Click(object sender, RoutedEventArgs e)
    {
        SaveUiToConfig();
        var name = Microsoft.VisualBasic.Interaction.InputBox(
            "Digite um nome para o novo perfil de conversão:", "Salvar perfil", "Meu perfil");
        if (string.IsNullOrWhiteSpace(name)) return;

        var preset = ConversionPreset.FromOptions(name.Trim(), "Perfil personalizado", _config.ToConversionOptions());
        _config.CustomPresets.Add(preset);
        ConfigService.Save(_config);
        InitPresets();
        PresetCombo.SelectedItem = preset;
    }

    private void DeletePreset_Click(object sender, RoutedEventArgs e)
    {
        if (PresetCombo.SelectedItem is not ConversionPreset preset || preset.IsBuiltIn) return;
        _config.CustomPresets.RemoveAll(p => p.Id == preset.Id);
        ConfigService.Save(_config);
        InitPresets();
    }

    private void Option_Changed(object sender, RoutedEventArgs e) => SaveUiToConfig();

    private void OutputLayoutCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        SaveUiToConfig();
        UpdateConvertButtonLabel();
    }

    private void UpdateConvertButtonLabel()
    {
        if (ConvertBtn == null) return;
        ConvertBtn.Content = _config.OutputLayout == OutputLayout.MergeAll ? "Converter e juntar" : "Converter";
    }

    private void ChooseDestFolder_Click(object sender, RoutedEventArgs e)
    {
        using var dlg = new System.Windows.Forms.FolderBrowserDialog { Description = "Escolha a pasta de destino dos .md" };
        if (Directory.Exists(_config.CustomDestinationFolder)) dlg.SelectedPath = _config.CustomDestinationFolder;
        if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK)
        {
            _config.CustomDestinationFolder = dlg.SelectedPath;
            CustomDestBox.Text = dlg.SelectedPath;
            DestCustomRadio.IsChecked = true;
            SaveUiToConfig();
        }
    }

    private void ChooseObsidianAttachments_Click(object sender, RoutedEventArgs e)
    {
        using var dlg = new System.Windows.Forms.FolderBrowserDialog { Description = "Escolha a pasta de anexos do Obsidian" };
        if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK)
        {
            _config.ObsidianAttachmentsFolder = dlg.SelectedPath;
            ObsidianAttachmentsBox.Text = dlg.SelectedPath;
            ObsidianCheck.IsChecked = true;
            SaveUiToConfig();
        }
    }

    private void ResetObsidianAttachments_Click(object sender, RoutedEventArgs e)
    {
        _config.ObsidianAttachmentsFolder = string.Empty;
        ObsidianAttachmentsBox.Text = "(pasta nome_imagens ao lado de cada .md)";
        SaveUiToConfig();
    }

    // ==================== QUEUE MANAGEMENT ====================

    public void AddPaths(IEnumerable<string> paths, bool resetExistingStatus = false)
    {
        var existingByPath = _items.ToDictionary(i => i.PdfPath, StringComparer.OrdinalIgnoreCase);

        foreach (var raw in paths)
        {
            if (File.Exists(raw) && raw.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase))
            {
                var full = Path.GetFullPath(raw);
                if (existingByPath.TryGetValue(full, out var existing))
                {
                    if (resetExistingStatus)
                    {
                        existing.Status = ConversionStatus.Queued;
                        existing.StatusText = "Na fila";
                    }
                }
                else
                {
                    var vm = new PdfItemViewModel(full);
                    _items.Add(vm);
                    existingByPath[full] = vm;
                }
            }
            else if (Directory.Exists(raw))
            {
                var baseDir = Path.GetFullPath(raw);
                foreach (var pdf in Directory.EnumerateFiles(baseDir, "*.pdf", SearchOption.AllDirectories))
                {
                    var full = Path.GetFullPath(pdf);
                    if (!existingByPath.ContainsKey(full))
                    {
                        var vm = new PdfItemViewModel(full, null, baseDir);
                        _items.Add(vm);
                        existingByPath[full] = vm;
                    }
                }
            }
        }
        UpdateListCounters();
    }

    private void UpdateListCounters()
    {
        FileCountText.Text = $"{_items.Count} arquivo(s)";
        EmptyOverlay.Visibility = _items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        bool hasErrors = _items.Any(i => i.Status is ConversionStatus.Error or ConversionStatus.Warning);
        RetryErrorsBtn.Visibility = hasErrors && !_isConverting ? Visibility.Visible : Visibility.Collapsed;
        _itemsView.Refresh();
    }

    private bool FilterPredicate(object obj)
    {
        if (obj is not PdfItemViewModel item) return false;
        if (FilterConverted?.IsChecked == true) return item.Status == ConversionStatus.Converted;
        if (FilterErrors?.IsChecked == true) return item.Status is ConversionStatus.Error or ConversionStatus.Warning;
        if (FilterPassword?.IsChecked == true) return item.Status == ConversionStatus.PasswordRequired;
        return true;
    }

    private void Filter_Changed(object sender, RoutedEventArgs e) => _itemsView?.Refresh();

    private void AddPdfs_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Adicionar arquivos PDF",
            Filter = "Arquivos PDF (*.pdf)|*.pdf",
            Multiselect = true
        };
        if (dlg.ShowDialog(this) == true)
            AddPaths(dlg.FileNames);
    }

    private void FromZotero_Click(object sender, RoutedEventArgs e)
    {
        var zDir = ZoteroService.FindZoteroDataDirectory();
        if (zDir == null)
        {
            using var dlg = new System.Windows.Forms.FolderBrowserDialog
            {
                Description = "Pasta de dados do Zotero não encontrada automaticamente. Selecione a pasta que contém zotero.sqlite:"
            };
            if (dlg.ShowDialog() != System.Windows.Forms.DialogResult.OK || !File.Exists(Path.Combine(dlg.SelectedPath, "zotero.sqlite")))
                return;
            zDir = dlg.SelectedPath;
        }

        var win = new ZoteroWindow(zDir) { Owner = this };
        if (win.ShowDialog() == true && win.SelectedEntries.Count > 0)
        {
            var existing = _items.Select(i => i.PdfPath).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in win.SelectedEntries)
            {
                var full = Path.GetFullPath(entry.PdfPath);
                if (!existing.Contains(full))
                {
                    _items.Add(new PdfItemViewModel(full, entry.Metadata));
                    existing.Add(full);
                }
            }
            UpdateListCounters();
            StatusSummaryText.Text = $"{win.SelectedEntries.Count} PDF(s) adicionado(s) do Zotero.";
        }
    }

    private void RemoveSelected_Click(object sender, RoutedEventArgs e)
    {
        var selected = PdfGrid.SelectedItems.Cast<PdfItemViewModel>().ToList();
        foreach (var s in selected) _items.Remove(s);
    }

    private void ClearList_Click(object sender, RoutedEventArgs e) => _items.Clear();

    private void MoveUp_Click(object sender, RoutedEventArgs e)
    {
        var selected = PdfGrid.SelectedItems.Cast<PdfItemViewModel>().OrderBy(i => _items.IndexOf(i)).ToList();
        foreach (var item in selected)
        {
            int idx = _items.IndexOf(item);
            if (idx > 0) _items.Move(idx, idx - 1);
        }
    }

    private void MoveDown_Click(object sender, RoutedEventArgs e)
    {
        var selected = PdfGrid.SelectedItems.Cast<PdfItemViewModel>().OrderByDescending(i => _items.IndexOf(i)).ToList();
        foreach (var item in selected)
        {
            int idx = _items.IndexOf(item);
            if (idx >= 0 && idx < _items.Count - 1) _items.Move(idx, idx + 1);
        }
    }

    private async void PreviewSelected_Click(object sender, RoutedEventArgs e)
    {
        if (PdfGrid.SelectedItem is not PdfItemViewModel item)
        {
            System.Windows.MessageBox.Show(this, "Selecione um PDF na lista para gerar a prévia.", "Prévia",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        SaveUiToConfig();
        var opts = _config.ToConversionOptions();
        opts.Password = item.Password;
        StatusSummaryText.Text = $"Gerando prévia de {item.FileName}...";
        var res = await _converter.ConvertSingleAsync(item.PdfPath, opts, item.ZoteroMetadata, previewOnly: true);
        StatusSummaryText.Text = "Pronto.";

        if (res.Status == ConversionStatus.Converted && res.GeneratedMarkdownPreview != null)
        {
            var win = new PreviewWindow(item.FileName, res.GeneratedMarkdownPreview) { Owner = this };
            win.ShowDialog();
        }
        else
        {
            System.Windows.MessageBox.Show(this, $"Não foi possível gerar a prévia: {res.DisplaySummary}", "Prévia",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void Window_DragOver(object sender, System.Windows.DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(System.Windows.DataFormats.FileDrop)
            ? System.Windows.DragDropEffects.Copy
            : System.Windows.DragDropEffects.None;
        e.Handled = true;
    }

    private void Window_Drop(object sender, System.Windows.DragEventArgs e)
    {
        if (_isConverting) return;
        if (e.Data.GetData(System.Windows.DataFormats.FileDrop) is string[] files)
            AddPaths(files);
    }

    private void Window_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.O && Keyboard.Modifiers == ModifierKeys.Control && !_isConverting)
        {
            AddPdfs_Click(sender, e);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape && _isConverting)
        {
            Stop_Click(sender, e);
            e.Handled = true;
        }
        else if (e.Key == Key.Delete && !_isConverting && PdfGrid.IsKeyboardFocusWithin)
        {
            RemoveSelected_Click(sender, e);
            e.Handled = true;
        }
        else if (e.Key == Key.Up && Keyboard.Modifiers == ModifierKeys.Alt && !_isConverting)
        {
            MoveUp_Click(sender, e);
            e.Handled = true;
        }
        else if (e.Key == Key.Down && Keyboard.Modifiers == ModifierKeys.Alt && !_isConverting)
        {
            MoveDown_Click(sender, e);
            e.Handled = true;
        }
    }

    private void PdfGrid_SelectionChanged(object sender, SelectionChangedEventArgs e) { }

    private void PdfGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (PdfGrid.SelectedItem is not PdfItemViewModel item) return;
        if (item.IsPasswordRequired)
        {
            _ = PromptPasswordsAndRetryAsync(new List<PdfItemViewModel> { item });
        }
        else if (item.IsConverted && File.Exists(item.OutputMarkdownPath))
        {
            Process.Start(new ProcessStartInfo(item.OutputMarkdownPath) { UseShellExecute = true });
        }
    }

    private void GridContextMenu_Opened(object sender, RoutedEventArgs e)
    {
        var sel = PdfGrid.SelectedItems.Cast<PdfItemViewModel>().ToList();
        CtxPasswordItem.Visibility = sel.Any(i => i.IsPasswordRequired) ? Visibility.Visible : Visibility.Collapsed;
        bool hasConverted = sel.Count == 1 && sel[0].IsConverted && File.Exists(sel[0].OutputMarkdownPath);
        CtxOpenMdItem.IsEnabled = hasConverted;
        CtxOpenFolderItem.IsEnabled = hasConverted;
        CtxPreviewItem.IsEnabled = sel.Count == 1;
    }

    private void CtxPassword_Click(object sender, RoutedEventArgs e)
    {
        var locked = PdfGrid.SelectedItems.Cast<PdfItemViewModel>().Where(i => i.IsPasswordRequired).ToList();
        if (locked.Count > 0) _ = PromptPasswordsAndRetryAsync(locked);
    }

    private void CtxOpenMd_Click(object sender, RoutedEventArgs e)
    {
        if (PdfGrid.SelectedItem is PdfItemViewModel item && File.Exists(item.OutputMarkdownPath))
            Process.Start(new ProcessStartInfo(item.OutputMarkdownPath) { UseShellExecute = true });
    }

    private void CtxOpenFolder_Click(object sender, RoutedEventArgs e)
    {
        if (PdfGrid.SelectedItem is PdfItemViewModel item && File.Exists(item.OutputMarkdownPath))
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{item.OutputMarkdownPath}\"") { UseShellExecute = true });
    }

    // ==================== CONVERSION EXECUTION ====================

    private async void Convert_Click(object sender, RoutedEventArgs e)
    {
        if (_items.Count == 0)
        {
            System.Windows.MessageBox.Show(this, "Adicione pelo menos um arquivo PDF à lista.", "PDF2MD",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        SaveUiToConfig();

        // Protect Zotero\storage from receiving .md files
        bool anyInZoteroStorage = _items.Any(i => ZoteroService.IsInsideZoteroStorage(i.PdfPath));
        if (anyInZoteroStorage && _config.DestinationMode == DestinationMode.SameAsPdf && _config.OutputLayout != OutputLayout.MergeAll)
        {
            var ask = System.Windows.MessageBox.Show(this,
                "Há PDFs da pasta interna do Zotero na lista. Para não misturar arquivos dentro do Zotero, escolha outra pasta de destino agora.",
                "Pasta de destino necessária", MessageBoxButton.OKCancel, MessageBoxImage.Information);
            if (ask != MessageBoxResult.OK) return;
            ChooseDestFolder_Click(sender, e);
            if (_config.DestinationMode != DestinationMode.CustomFolder || string.IsNullOrWhiteSpace(_config.CustomDestinationFolder))
                return;
        }

        // Choose which items to run: pending ones, or all if everything already converted
        var targets = _items.Where(i => i.Status != ConversionStatus.Converted).ToList();
        if (targets.Count == 0)
            targets = _items.ToList();

        await RunBatchAsync(targets);
    }

    private async void RetryErrors_Click(object sender, RoutedEventArgs e)
    {
        var targets = _items.Where(i => i.Status is ConversionStatus.Error or ConversionStatus.Warning).ToList();
        if (targets.Count > 0) await RunBatchAsync(targets);
    }

    private void Stop_Click(object sender, RoutedEventArgs e)
    {
        _batchCts?.Cancel();
        StatusSummaryText.Text = "Interrompendo...";
    }

    private void SetConvertingState(bool converting)
    {
        _isConverting = converting;
        ConvertBtn.IsEnabled = !converting;
        StopBtn.IsEnabled = converting;
        ConfigPanelCard.IsEnabled = !converting;
        AddPdfsBtn.IsEnabled = !converting;
        ZoteroBtn.IsEnabled = !converting;
        RemoveBtn.IsEnabled = !converting;
        ClearBtn.IsEnabled = !converting;
        MoveUpBtn.IsEnabled = !converting;
        MoveDownBtn.IsEnabled = !converting;
        PreviewBtn.IsEnabled = !converting;
        UpdateListCounters();
    }

    private async Task RunBatchAsync(List<PdfItemViewModel> targets)
    {
        var opts = _config.ToConversionOptions();
        string? mergePath = null;

        if (opts.OutputLayout == OutputLayout.MergeAll)
        {
            var suggestedFolder = targets.FirstOrDefault()?.FolderPath ?? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            var suggestedName = Path.GetFileName(suggestedFolder.TrimEnd('\\', '/')) + ".md";
            var saveDlg = new Microsoft.Win32.SaveFileDialog
            {
                Title = "Salvar arquivo Markdown unificado",
                Filter = "Markdown (*.md)|*.md",
                InitialDirectory = Directory.Exists(suggestedFolder) ? suggestedFolder : null,
                FileName = suggestedName
            };
            if (saveDlg.ShowDialog(this) != true) return;
            mergePath = saveDlg.FileName;
        }

        SetConvertingState(true);
        _batchCts = new CancellationTokenSource();
        var ct = _batchCts.Token;
        var sw = Stopwatch.StartNew();

        BatchProgress.Maximum = 100;
        BatchProgress.Value = 0;
        BatchPercentText.Text = "0%";
        BatchPercentText.Visibility = Visibility.Visible;
        OpenReportLinkBtn.Visibility = Visibility.Collapsed;

        // Reset progress of all items in this batch
        foreach (var t in targets)
            t.ProgressPercent = 0;

        var results = new List<ConversionResult>();
        var progressLock = new object();
        var itemProgress = new double[targets.Count];
        int completedCount = 0;

        void RefreshOverallProgress()
        {
            double overall;
            int doneSnap;
            lock (progressLock)
            {
                overall = targets.Count > 0 ? itemProgress.Sum() / targets.Count : 0;
                doneSnap = completedCount;
            }
            BatchProgress.Value = overall;
            BatchPercentText.Text = $"{(int)Math.Round(overall)}%";
            StatusSummaryText.Text = targets.Count > 1
                ? $"Progresso geral: {(int)Math.Round(overall)}% — {doneSnap} de {targets.Count} arquivo(s) concluído(s)"
                : $"Convertendo... {(int)Math.Round(overall)}%";
        }

        try
        {
            if (opts.OutputLayout == OutputLayout.MergeAll && mergePath != null)
            {
                var inputList = targets.Select(t => (t.PdfPath, t.ZoteroMetadata, t.Password)).ToList();
                var (resList, _) = await _converter.ConvertAndMergeAsync(
                    inputList,
                    mergePath,
                    opts,
                    onItemCompleted: (idx, r) =>
                    {
                        lock (progressLock)
                        {
                            itemProgress[idx] = 100;
                            completedCount = idx + 1;
                        }
                        Dispatcher.Invoke(() =>
                        {
                            targets[idx].ApplyResult(r);
                            RefreshOverallProgress();
                        });
                    },
                    onItemPageProgress: (idx, cur, tot) =>
                    {
                        double pct = tot > 0 ? (double)cur / tot * 100.0 : 0;
                        lock (progressLock) itemProgress[idx] = pct;
                        Dispatcher.BeginInvoke(() =>
                        {
                            targets[idx].Status = ConversionStatus.Converting;
                            targets[idx].ReportPageProgress(cur, tot);
                            RefreshOverallProgress();
                        });
                    },
                    ct: ct);
                results.AddRange(resList);
            }
            else
            {
                int concurrency = opts.Mode == ConversionMode.Detailed
                    ? Math.Min(2, opts.MaxParallelism)
                    : opts.MaxParallelism;
                using var sem = new SemaphoreSlim(concurrency);
                var tasks = targets.Select(async (item, idx) =>
                {
                    await sem.WaitAsync(ct);
                    try
                    {
                        Dispatcher.Invoke(() =>
                        {
                            item.Status = ConversionStatus.Converting;
                            item.ProgressPercent = 0;
                            item.StatusText = "Convertendo... 0%";
                        });

                        var itemOpts = opts.Clone();
                        itemOpts.Password = item.Password;
                        itemOpts.BaseInputFolder = item.BaseInputFolder;

                        var lastUiUpdate = DateTime.MinValue;
                        var r = await _converter.ConvertSingleAsync(
                            item.PdfPath,
                            itemOpts,
                            item.ZoteroMetadata,
                            onPageProgress: (cur, tot) =>
                            {
                                double pct = tot > 0 ? (double)cur / tot * 100.0 : 0;
                                lock (progressLock) itemProgress[idx] = pct;

                                var now = DateTime.UtcNow;
                                if (cur == 0 || cur == tot || (now - lastUiUpdate).TotalMilliseconds >= 120)
                                {
                                    lastUiUpdate = now;
                                    Dispatcher.BeginInvoke(() =>
                                    {
                                        if (item.Status == ConversionStatus.Converting)
                                            item.ReportPageProgress(cur, tot);
                                        RefreshOverallProgress();
                                    });
                                }
                            },
                            ct: ct);

                        lock (results) results.Add(r);
                        lock (progressLock)
                        {
                            itemProgress[idx] = 100;
                            completedCount++;
                        }

                        Dispatcher.Invoke(() =>
                        {
                            item.ApplyResult(r);
                            RefreshOverallProgress();
                        });
                    }
                    finally
                    {
                        sem.Release();
                    }
                }).ToList();

                await Task.WhenAll(tasks);
            }
        }
        catch (OperationCanceledException)
        {
            foreach (var item in targets.Where(t => t.Status is ConversionStatus.Queued or ConversionStatus.Converting))
            {
                item.Status = ConversionStatus.Cancelled;
                item.StatusText = "Interrompido";
            }
        }
        finally
        {
            sw.Stop();
            SetConvertingState(false);
            _batchCts?.Dispose();
            _batchCts = null;
        }

        // Prompt for passwords at end of batch if window is visible
        var locked = targets.Where(t => t.IsPasswordRequired).ToList();
        if (locked.Count > 0 && IsVisible)
        {
            await PromptPasswordsAndRetryAsync(locked, isEndOfBatch: true);
        }

        // Write single CSV report for the whole batch
        var allResults = targets.Select(t => t.LastResult).Where(r => r != null).Cast<ConversionResult>().ToList();
        if (allResults.Count > 0)
        {
            _lastReportPath = CsvReportService.WriteBatchReport(allResults, retentionDays: _config.ReportRetentionDays);
            OpenReportLinkBtn.Visibility = Visibility.Visible;
        }

        UpdateBatchSummaryText(targets, sw.Elapsed.TotalSeconds);
    }

    private async Task PromptPasswordsAndRetryAsync(List<PdfItemViewModel> lockedItems, bool isEndOfBatch = false)
    {
        string? sharedPwd = null;
        for (int i = 0; i < lockedItems.Count; i++)
        {
            var item = lockedItems[i];
            bool wrongPwd = false;

            while (true)
            {
                string? pwdToTry = sharedPwd;
                if (pwdToTry == null)
                {
                    var dlg = new PasswordWindow(item.FileName, i + 1, lockedItems.Count, wrongPwd) { Owner = this };
                    dlg.ShowDialog();
                    if (dlg.Action == PasswordDialogAction.SkipAll) return;
                    if (dlg.Action == PasswordDialogAction.Skip) break;

                    pwdToTry = dlg.PasswordValue;
                    if (dlg.ApplyToOthers) sharedPwd = pwdToTry;
                }

                var opts = _config.ToConversionOptions();
                opts.Password = pwdToTry;
                opts.BaseInputFolder = item.BaseInputFolder;

                item.Status = ConversionStatus.Converting;
                item.StatusText = "Convertendo...";
                var res = await _converter.ConvertSingleAsync(item.PdfPath, opts, item.ZoteroMetadata);
                item.ApplyResult(res);

                if (res.Status == ConversionStatus.PasswordRequired)
                {
                    wrongPwd = true;
                    sharedPwd = null; // Don't keep retrying wrong shared password
                    continue;
                }

                item.Password = pwdToTry;
                break;
            }
        }

        if (!isEndOfBatch)
            UpdateBatchSummaryText(_items.ToList(), 0);
    }

    private void UpdateBatchSummaryText(List<PdfItemViewModel> batch, double elapsedSec)
    {
        int ok = batch.Count(i => i.Status == ConversionStatus.Converted);
        int err = batch.Count(i => i.Status == ConversionStatus.Error);
        int warn = batch.Count(i => i.Status == ConversionStatus.Warning);
        int pwd = batch.Count(i => i.Status == ConversionStatus.PasswordRequired);
        int skip = batch.Count(i => i.Status == ConversionStatus.Skipped);

        var parts = new List<string> { $"Concluído: {ok} de {batch.Count} convertido(s)." };
        if (skip > 0) parts.Add($"{skip} pulado(s).");
        if (warn > 0) parts.Add($"{warn} aviso(s).");
        if (pwd > 0) parts.Add($"{pwd} pede(m) senha.");
        if (err > 0) parts.Add($"{err} com erro.");
        if (elapsedSec > 0) parts.Add($"(em {elapsedSec:0.0} s)");

        StatusSummaryText.Text = string.Join(" ", parts);
        UpdateListCounters();
    }

    // ==================== WATCHER, TRAY & SINGLE INSTANCE ====================

    private void WatchEnabled_Changed(object sender, RoutedEventArgs e)
    {
        if (_isLoadingUi) return;

        bool enable = WatchEnabledCheck.IsChecked == true;
        if (enable && (string.IsNullOrWhiteSpace(_config.WatchFolder) || !Directory.Exists(_config.WatchFolder)))
        {
            ChooseWatchFolder_Click(sender, e);
            if (string.IsNullOrWhiteSpace(_config.WatchFolder) || !Directory.Exists(_config.WatchFolder))
            {
                _isLoadingUi = true;
                WatchEnabledCheck.IsChecked = false;
                _isLoadingUi = false;
                return;
            }
        }

        _config.WatchEnabled = enable;
        StartWithWindowsCheck.IsEnabled = enable;
        if (!enable)
        {
            _config.StartWithWindows = false;
            StartWithWindowsCheck.IsChecked = false;
            ShellIntegrationService.SetStartupEnabled(false);
            _watcher.Stop();
        }
        else
        {
            var existing = FolderWatcherService.FindUnconvertedPdfs(_config.WatchFolder, _config.WatchIncludeSubfolders);
            if (existing.Count > 0)
            {
                var ans = System.Windows.MessageBox.Show(this,
                    $"Existem {existing.Count} PDF(s) sem .md nesta pasta. Deseja convertê-los agora?",
                    "Pasta vigiada", MessageBoxButton.YesNo, MessageBoxImage.Question);
                if (ans == MessageBoxResult.Yes)
                {
                    foreach (var p in existing) _ = ConvertWatchedFileAsync(p);
                }
            }
            _config.LastWatchCheckUtc = DateTime.UtcNow;
            _watcher.Start(_config.WatchFolder, _config.WatchIncludeSubfolders);
        }
        ConfigService.Save(_config);
    }

    private void ChooseWatchFolder_Click(object sender, RoutedEventArgs e)
    {
        using var dlg = new System.Windows.Forms.FolderBrowserDialog { Description = "Escolha a pasta para vigiar automaticamente" };
        if (Directory.Exists(_config.WatchFolder)) dlg.SelectedPath = _config.WatchFolder;
        if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK)
        {
            _config.WatchFolder = dlg.SelectedPath;
            WatchFolderBox.Text = dlg.SelectedPath;
            if (_config.WatchEnabled)
                _watcher.Start(_config.WatchFolder, _config.WatchIncludeSubfolders);
            ConfigService.Save(_config);
        }
    }

    private void WatchOption_Changed(object sender, RoutedEventArgs e)
    {
        if (_isLoadingUi) return;
        _config.WatchIncludeSubfolders = WatchSubfoldersCheck.IsChecked == true;
        if (_config.WatchEnabled)
            _watcher.Start(_config.WatchFolder, _config.WatchIncludeSubfolders);
        ConfigService.Save(_config);
    }

    private void StartWithWindows_Changed(object sender, RoutedEventArgs e)
    {
        if (_isLoadingUi) return;
        _config.StartWithWindows = StartWithWindowsCheck.IsChecked == true;
        ShellIntegrationService.SetStartupEnabled(_config.StartWithWindows);
        ConfigService.Save(_config);
    }

    private void StartWatcherAndCatchUp()
    {
        var missed = FolderWatcherService.FindUnconvertedPdfs(
            _config.WatchFolder, _config.WatchIncludeSubfolders, _config.LastWatchCheckUtc);
        foreach (var p in missed) _ = ConvertWatchedFileAsync(p);
        _config.LastWatchCheckUtc = DateTime.UtcNow;
        ConfigService.Save(_config);
        _watcher.Start(_config.WatchFolder, _config.WatchIncludeSubfolders);
    }

    private void OnWatcherPdfReady(string pdfPath) => _ = ConvertWatchedFileAsync(pdfPath);

    private async Task ConvertWatchedFileAsync(string pdfPath)
    {
        var opts = _config.ToConversionOptions();
        // Watch folder always writes 1 .md per PDF (or chapters), never merges
        if (opts.OutputLayout == OutputLayout.MergeAll)
            opts.OutputLayout = OutputLayout.OnePerPdf;

        var res = await _converter.ConvertSingleAsync(pdfPath, opts);
        CsvReportService.AppendWatchReport(res, _config.ReportRetentionDays);
        _config.LastWatchCheckUtc = DateTime.UtcNow;
        ConfigService.Save(_config);

        Dispatcher.Invoke(() =>
        {
            var existing = _items.FirstOrDefault(i => i.PdfPath.Equals(pdfPath, StringComparison.OrdinalIgnoreCase));
            if (existing == null)
            {
                existing = new PdfItemViewModel(pdfPath);
                _items.Add(existing);
            }
            existing.ApplyResult(res);

            if (!IsVisible && _trayIcon != null)
            {
                var title = res.Status == ConversionStatus.PasswordRequired ? "PDF2MD — PDF com senha" : "PDF2MD — Pasta vigiada";
                var msg = $"{Path.GetFileName(pdfPath)}: {res.DisplaySummary}";
                _trayIcon.ShowBalloonTip(4000, title, msg, System.Windows.Forms.ToolTipIcon.Info);
            }
        });
    }

    public void HandleSingleInstancePayload(SingleInstancePayload payload)
    {
        if (payload.ShowWindow)
            RestoreFromTray();

        if (payload.Paths.Count > 0)
        {
            AddPaths(payload.Paths, resetExistingStatus: payload.AutoConvert);
            if (payload.AutoConvert && !_isConverting)
            {
                var toRun = _items.Where(i => i.Status == ConversionStatus.Queued).ToList();
                if (toRun.Count > 0) _ = RunBatchAsync(toRun);
            }
        }
    }

    private void SetupTrayIcon()
    {
        try
        {
            var exe = ShellIntegrationService.GetCurrentExePath();
            var icon = !string.IsNullOrEmpty(exe) && File.Exists(exe)
                ? System.Drawing.Icon.ExtractAssociatedIcon(exe)
                : System.Drawing.SystemIcons.Application;

            var menu = new System.Windows.Forms.ContextMenuStrip();
            var openItem = new System.Windows.Forms.ToolStripMenuItem("Abrir PDF2MD", null, (_, _) => Dispatcher.Invoke(RestoreFromTray));
            var pauseItem = new System.Windows.Forms.ToolStripMenuItem("Pausar vigilância");
            pauseItem.Click += (_, _) =>
            {
                _watcher.SetPaused(!_watcher.IsPaused);
                pauseItem.Text = _watcher.IsPaused ? "Retomar vigilância" : "Pausar vigilância";
            };
            var exitItem = new System.Windows.Forms.ToolStripMenuItem("Sair", null, (_, _) => Dispatcher.Invoke(ForceExit));

            menu.Items.Add(openItem);
            menu.Items.Add(pauseItem);
            menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
            menu.Items.Add(exitItem);

            _trayIcon = new System.Windows.Forms.NotifyIcon
            {
                Icon = icon,
                Text = "PDF2MD — Conversor de PDF para Markdown",
                ContextMenuStrip = menu,
                Visible = true
            };
            _trayIcon.DoubleClick += (_, _) => Dispatcher.Invoke(RestoreFromTray);
            _trayIcon.BalloonTipClicked += (_, _) => Dispatcher.Invoke(RestoreFromTray);
        }
        catch { }
    }

    private void RestoreFromTray()
    {
        Show();
        WindowState = WindowState.Normal;
        Activate();
    }

    private void ForceExit()
    {
        _isExiting = true;
        _watcher.Stop();
        if (_trayIcon != null)
        {
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
            _trayIcon = null;
        }
        Close();
    }

    private void MainWindow_StateChanged(object? sender, EventArgs e)
    {
        if (WindowState == WindowState.Minimized && _config.WatchEnabled)
            Hide();
    }

    private void MainWindow_Closing(object? sender, CancelEventArgs e)
    {
        if (!_isExiting && _config.WatchEnabled)
        {
            e.Cancel = true;
            Hide();
            return;
        }
        _watcher.Stop();
        if (_trayIcon != null)
        {
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
            _trayIcon = null;
        }
    }

    public async Task CaptureDocumentationScreenshotsAsync(string outDir)
    {
        Directory.CreateDirectory(outDir);
        _isLoadingUi = true;
        try
        {
            _items.Clear();
            var i1 = new PdfItemViewModel(@"D:\Pesquisa\2025_Goldstein_Cognitive_Neuroscience.pdf");
            i1.ApplyResult(new ConversionResult { Status = ConversionStatus.Converted, PageCount = 36, ImageCount = 70, TableCount = 8, OutputMarkdownPath = @"D:\CofreObsidian\Leituras\Goldstein2025.md" });

            var i2 = new PdfItemViewModel(@"D:\Pesquisa\2022_Myers_Psychology_Extract.pdf");
            i2.ApplyResult(new ConversionResult { Status = ConversionStatus.Converted, PageCount = 95, ImageCount = 62, TableCount = 4, AnnotationCount = 12, OutputMarkdownPath = @"D:\CofreObsidian\Leituras\Myers2022.md" });

            var i3 = new PdfItemViewModel(@"D:\Pesquisa\Introducao_a_Psicologia_cap01.pdf");
            i3.Status = ConversionStatus.Converting;
            i3.ReportPageProgress(34, 50);

            var i4 = new PdfItemViewModel(@"D:\Pesquisa\Documento_Protegido_Editorial.pdf");
            i4.ApplyResult(new ConversionResult { Status = ConversionStatus.PasswordRequired, Detail = "Pede senha — clique duas vezes" });

            var i5 = new PdfItemViewModel(@"D:\Pesquisa\Arquivo_Corrompido_Download.pdf");
            i5.ApplyResult(new ConversionResult { Status = ConversionStatus.Error, Detail = "Arquivo PDF inválido ou danificado" });

            _items.Add(i1); _items.Add(i2); _items.Add(i3); _items.Add(i4); _items.Add(i5);
            UpdateListCounters();

            BatchProgress.Maximum = 100;
            BatchProgress.Value = 67;
            BatchPercentText.Text = "67%";
            BatchPercentText.Visibility = Visibility.Visible;
            StatusSummaryText.Text = "Progresso geral: 67% — 2 de 5 arquivo(s) concluído(s)";
            OpenReportLinkBtn.Visibility = Visibility.Visible;

            PopulateVisionModels(new List<string> { "qwen3-vl:8b", "llama3.2-vision:latest", "gemma3:12b" });
            VisionModelCombo.Text = "qwen3-vl:8b";
            VisionStatusText.Text = "✓ Conectado ao modelo 'qwen3-vl:8b' com sucesso (1,4 s).";
            VisionStatusText.SetResourceReference(TextBlock.ForegroundProperty, "SuccessForegroundBrush");

            // 1. Light Mode - Conversão
            ThemeService.ApplyTheme(false);
            ThemeToggleBtn.Content = "Modo Escuro";
            TabConv.IsChecked = true;
            ConfigTab_Changed(this, new RoutedEventArgs());
            await SaveWindowPngAsync(this, Path.Combine(outDir, "01_visao_geral_claro.png"));

            // 2. Dark Mode - Conversão
            ThemeService.ApplyTheme(true);
            ThemeToggleBtn.Content = "Modo Claro";
            await SaveWindowPngAsync(this, Path.Combine(outDir, "02_modo_escuro.png"));

            // 3. Light Mode - Destino
            ThemeService.ApplyTheme(false);
            ThemeToggleBtn.Content = "Modo Escuro";
            TabDest.IsChecked = true;
            ConfigTab_Changed(this, new RoutedEventArgs());
            await SaveWindowPngAsync(this, Path.Combine(outDir, "03_aba_destino.png"));

            // 4. Light Mode - Obsidian & Zotero
            TabObsZot.IsChecked = true;
            ConfigTab_Changed(this, new RoutedEventArgs());
            await SaveWindowPngAsync(this, Path.Combine(outDir, "04_aba_obsidian_zotero.png"));

            // 5. Light Mode - Pasta vigiada
            TabWatch.IsChecked = true;
            ConfigTab_Changed(this, new RoutedEventArgs());
            await SaveWindowPngAsync(this, Path.Combine(outDir, "05_aba_pasta_vigiada.png"));

            // 6. Dark Mode - DOI & IA
            ThemeService.ApplyTheme(true);
            ThemeToggleBtn.Content = "Modo Claro";
            TabExtras.IsChecked = true;
            ConfigTab_Changed(this, new RoutedEventArgs());
            await SaveWindowPngAsync(this, Path.Combine(outDir, "06_aba_doi_ia.png"));

            // 7. Preview Window (Light Mode)
            ThemeService.ApplyTheme(false);
            var sampleMd = """
---
title: "A Escuta Clínica na Psicologia Contemporânea"
author:
  - "Ana Clara Ribeiro"
  - "João Pedro da Silva"
year: 2026
journal: "Revista Brasileira de Psicologia"
doi: "10.1590/1413-8271.2026.0042"
url: "https://doi.org/10.1590/1413-8271.2026.0042"
zotero: "zotero://select/library/items/X8K9M2P1"
keywords:
  - "vínculo terapêutico"
  - "escuta clínica"
tags:
  - "vínculo-terapêutico"
  - "escuta-clínica"
pages: 14
source: "Ribeiro2026.pdf"
converted: 2026-12-23
---

[p. 1] ^p-1

# A Escuta Clínica na Psicologia Contemporânea

**Resumo:** Este artigo discute a função da *escuta qualificada* no atendimento psicológico e apresenta o índice de consistência interna $\alpha \geq 0{,}84$.

$$
\alpha = \frac{k}{k - 1} \left( 1 - \frac{\sum_{i=1}^{k} \sigma_i^2}{\sigma_X^2} \right) \tag{1}
$$

![[Ribeiro2026 - p001 - formula 1.png]]

## Anotações e Destaques

> [!quote] Highlight (p. 3 — Zotero)
> A qualidade da aliança terapêutica prediz a adesão ao tratamento.
>
> **Comentário:** Citar na introdução do capítulo 2.
""";
            var prev = new PreviewWindow("Ribeiro2026.pdf", sampleMd) { Owner = this };
            prev.Show();
            await SaveWindowPngAsync(prev, Path.Combine(outDir, "07_previa_markdown.png"));
            prev.Close();
        }
        finally
        {
            _isExiting = true;
            _isLoadingUi = false;
        }
    }

    private static async Task SaveWindowPngAsync(Window win, string filePath)
    {
        win.UpdateLayout();
        await Task.Delay(250);
        win.UpdateLayout();

        var root = (System.Windows.Media.Visual)win.Content;
        var fe = (FrameworkElement)win.Content;
        double dpi = 144.0;
        double scale = dpi / 96.0;
        int w = Math.Max(1, (int)Math.Ceiling(fe.ActualWidth * scale));
        int h = Math.Max(1, (int)Math.Ceiling(fe.ActualHeight * scale));

        var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap(w, h, dpi, dpi, System.Windows.Media.PixelFormats.Pbgra32);
        rtb.Render(root);

        var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(rtb));
        using var fs = File.Create(filePath);
        encoder.Save(fs);
    }
}
