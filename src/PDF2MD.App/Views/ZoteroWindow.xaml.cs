using System.Windows;
using PDF2MD.App.Services;
using PDF2MD.Core.Integrations;

namespace PDF2MD.App.Views;

public partial class ZoteroWindow : Window
{
    private readonly string _zoteroDir;
    public List<ZoteroPdfEntry> SelectedEntries { get; private set; } = new();

    public ZoteroWindow(string zoteroDir)
    {
        InitializeComponent();
        _zoteroDir = zoteroDir;
        SourceInitialized += (_, _) => ThemeService.ApplyWindowTitleBar(this, ThemeService.IsDark);
        DbPathText.Text = $"Leitura segura (somente cópia) de: {zoteroDir}";
        Loaded += (_, _) => LoadTree();
    }

    private void LoadTree()
    {
        try
        {
            var roots = ZoteroService.LoadLibrariesAndCollections(_zoteroDir);
            CollectionsTree.ItemsSource = roots;
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show(this, $"Erro ao ler biblioteca do Zotero:\n{ex.Message}", "Zotero",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void CollectionsTree_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e) => RefreshCount();

    private void IncludeSubCheck_Changed(object sender, RoutedEventArgs e) => RefreshCount();

    private void RefreshCount()
    {
        if (CollectionsTree.SelectedItem is not ZoteroCollectionNode node)
        {
            SelectedEntries.Clear();
            AddBtn.IsEnabled = false;
            CountText.Text = "Selecione uma coleção para ver quantos PDFs entram.";
            return;
        }

        try
        {
            var all = ZoteroService.LoadPdfsForNode(_zoteroDir, node, IncludeSubCheck.IsChecked == true);
            var local = all.Where(x => x.ExistsOnDisk).ToList();
            int missing = all.Count - local.Count;
            SelectedEntries = local;

            CountText.Text = missing > 0
                ? $"{local.Count} PDF(s) disponível(is) neste PC ({missing} não baixado(s) ficam de fora)."
                : $"{local.Count} PDF(s) encontrado(s).";
            AddBtn.IsEnabled = local.Count > 0;
        }
        catch (Exception ex)
        {
            CountText.Text = $"Erro ao consultar coleção: {ex.Message}";
            AddBtn.IsEnabled = false;
        }
    }

    private void Add_Click(object sender, RoutedEventArgs e) => DialogResult = true;
    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}
