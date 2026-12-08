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
    private bool _confirmed;

    public AppMessageBox(
        string title,
        string message,
        AppMessageKind kind = AppMessageKind.Info,
        string confirmText = "Понятно",
        string? cancelText = null,
        bool isDangerConfirm = false)
    {
        InitializeComponent();
        Title = title;
        TitleTextBlock.Text = title;
        MessageTextBlock.Text = message;
        ConfirmButton.Content = confirmText;

        if (!string.IsNullOrEmpty(cancelText))
        {
            CancelButton.Content = cancelText;
            CancelButton.Visibility = Visibility.Visible;
        }

        if (isDangerConfirm)
        {
            ConfirmButton.Style = (Style)FindResource("DangerButtonStyle");
            ConfirmButton.IsDefault = false;
        }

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

    public static void Show(
        string title,
        string message,
        AppMessageKind kind = AppMessageKind.Info,
        Window? owner = null,
        Action<Window?>? onDialogStateChanged = null)
    {
        var dialog = new AppMessageBox(title, message, kind);
        AttachOwner(dialog, owner);
        ShowTracked(dialog, onDialogStateChanged);
    }

    public static bool Confirm(
        string title,
        string message,
        string confirmText = "Подтвердить",
        string cancelText = "Отмена",
        AppMessageKind kind = AppMessageKind.Warning,
        bool isDangerConfirm = false,
        Window? owner = null,
        Action<Window?>? onDialogStateChanged = null)
    {
        var dialog = new AppMessageBox(title, message, kind, confirmText, cancelText, isDangerConfirm);
        AttachOwner(dialog, owner);
        ShowTracked(dialog, onDialogStateChanged);
        return dialog._confirmed;
    }

    private static void ShowTracked(Window dialog, Action<Window?>? onDialogStateChanged)
    {
        onDialogStateChanged?.Invoke(dialog);
        try
        {
            dialog.ShowDialog();
        }
        finally
        {
            onDialogStateChanged?.Invoke(null);
        }
    }

    private static void AttachOwner(Window dialog, Window? owner)
    {
        if (owner is not null && owner.IsVisible)
        {
            dialog.Owner = owner;
            dialog.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        }
        else
        {
            dialog.Topmost = true;
            dialog.ShowInTaskbar = true;
        }
    }

    private void OnOkClick(object sender, RoutedEventArgs e)
    {
        _confirmed = true;
        Close();
    }

    private void OnCancelClick(object sender, RoutedEventArgs e)
    {
        _confirmed = false;
        Close();
    }
}
