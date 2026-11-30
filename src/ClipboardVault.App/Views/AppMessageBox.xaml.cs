using System.Windows;
using System.Windows.Media;

namespace ClipboardVault.App.Views;

public enum AppMessageKind
{
    Info,
    Warning,
    Error
}

public partial class AppMessageBox : Window
{
    public AppMessageBox(string title, string message, AppMessageKind kind = AppMessageKind.Info)
    {
        InitializeComponent();
        Title = title;
        TitleTextBlock.Text = title;
        MessageTextBlock.Text = message;

        switch (kind)
        {
            case AppMessageKind.Warning:
                BadgeBorder.Background = new SolidColorBrush(Color.FromRgb(217, 119, 6));
                BadgeGlyph.Text = "!";
                break;
            case AppMessageKind.Error:
                BadgeBorder.Background = new SolidColorBrush(Color.FromRgb(220, 38, 38));
                BadgeGlyph.Text = "✕";
                break;
            default:
                BadgeBorder.Background = new SolidColorBrush(Color.FromRgb(37, 99, 235));
                BadgeGlyph.Text = "i";
                break;
        }
    }

    public static void Show(string title, string message, AppMessageKind kind = AppMessageKind.Info, Window? owner = null)
    {
        var dialog = new AppMessageBox(title, message, kind);
        if (owner is not null && owner.IsVisible)
        {
            dialog.Owner = owner;
            dialog.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        }

        dialog.ShowDialog();
    }

    private void OnOkClick(object sender, RoutedEventArgs e)
    {
        Close();
    }
}
