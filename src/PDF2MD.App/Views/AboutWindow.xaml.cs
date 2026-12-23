using System.Windows;
using PDF2MD.App.Services;

namespace PDF2MD.App.Views;

public partial class AboutWindow : Window
{
    public AboutWindow()
    {
        InitializeComponent();
        SourceInitialized += (_, _) => ThemeService.ApplyWindowTitleBar(this, ThemeService.IsDark);
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
