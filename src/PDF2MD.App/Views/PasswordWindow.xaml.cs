using System.Windows;
using PDF2MD.App.Services;

namespace PDF2MD.App.Views;

public enum PasswordDialogAction
{
    Convert,
    Skip,
    SkipAll
}

public partial class PasswordWindow : Window
{
    public PasswordDialogAction Action { get; private set; } = PasswordDialogAction.Skip;
    public string PasswordValue => ShowPwdCheck.IsChecked == true ? PlainBox.Text : PwdBox.Password;
    public bool ApplyToOthers => TryOthersCheck.IsChecked == true;

    public PasswordWindow(string fileName, int currentIndex, int totalCount, bool showWrongPasswordError)
    {
        InitializeComponent();
        SourceInitialized += (_, _) => ThemeService.ApplyWindowTitleBar(this, ThemeService.IsDark);

        HeaderText.Text = totalCount > 1
            ? $"PDF protegido por senha ({currentIndex} de {totalCount})"
            : "PDF protegido por senha";
        FileNameText.Text = fileName;
        ErrorBanner.Visibility = showWrongPasswordError ? Visibility.Visible : Visibility.Collapsed;

        int remaining = totalCount - currentIndex;
        if (remaining > 0)
        {
            TryOthersCheck.Content = $"Tentar esta senha também nos outros {remaining} PDF(s) com senha";
            TryOthersCheck.Visibility = Visibility.Visible;
            SkipAllBtn.Visibility = Visibility.Visible;
        }

        Loaded += (_, _) => PwdBox.Focus();
    }

    private void ShowPwdCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (ShowPwdCheck.IsChecked == true)
        {
            PlainBox.Text = PwdBox.Password;
            PlainBox.Visibility = Visibility.Visible;
            PwdBox.Visibility = Visibility.Collapsed;
            PlainBox.Focus();
            PlainBox.CaretIndex = PlainBox.Text.Length;
        }
        else
        {
            PwdBox.Password = PlainBox.Text;
            PwdBox.Visibility = Visibility.Visible;
            PlainBox.Visibility = Visibility.Collapsed;
            PwdBox.Focus();
        }
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        Action = PasswordDialogAction.Convert;
        DialogResult = true;
    }

    private void Skip_Click(object sender, RoutedEventArgs e)
    {
        Action = PasswordDialogAction.Skip;
        DialogResult = false;
    }

    private void SkipAll_Click(object sender, RoutedEventArgs e)
    {
        Action = PasswordDialogAction.SkipAll;
        DialogResult = false;
    }
}
