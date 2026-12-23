using System.Windows;
using PDF2MD.App.Services;

namespace PDF2MD.App.Views;

public partial class PreviewWindow : Window
{
    public PreviewWindow(string fileName, string markdownText)
    {
        InitializeComponent();
        SourceInitialized += (_, _) => ThemeService.ApplyWindowTitleBar(this, ThemeService.IsDark);
        TitleText.Text = $"Prévia — {fileName}";
        MarkdownBox.Text = markdownText;
    }

    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        System.Windows.Clipboard.SetText(MarkdownBox.Text);
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
