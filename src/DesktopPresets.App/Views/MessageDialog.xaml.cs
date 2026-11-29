using System.Windows;
using System.Windows.Media;
using Application = System.Windows.Application;
using Color = System.Windows.Media.Color;
using ColorConverter = System.Windows.Media.ColorConverter;

namespace DesktopPresets.App.Views;

/// <summary>
/// Тематическое диалоговое окно сообщений в стиле Zapret-AU.
/// </summary>
public partial class MessageDialog : Window
{
    public MessageBoxResult Result { get; private set; } = MessageBoxResult.None;

    public MessageDialog(string message, string title, MessageBoxButton buttons, MessageBoxImage image)
    {
        InitializeComponent();
        Title = title;
        MessageTextBlock.Text = message;

        ConfigureIcon(image);
        ConfigureButtons(buttons);
    }

    private void ConfigureIcon(MessageBoxImage image)
    {
        var (glyph, bgHex) = image switch
        {
            MessageBoxImage.Question => ("?", "#4F46E5"),
            MessageBoxImage.Warning => ("!", "#D97706"),
            MessageBoxImage.Error => ("✕", "#DC2626"),
            _ => ("i", "#2563EB")
        };

        IconGlyph.Text = glyph;
        IconBadge.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(bgHex));
    }

    private void ConfigureButtons(MessageBoxButton buttons)
    {
        switch (buttons)
        {
            case MessageBoxButton.YesNo:
                YesButton.Visibility = Visibility.Visible;
                NoButton.Visibility = Visibility.Visible;
                YesButton.IsDefault = true;
                NoButton.IsCancel = true;
                Result = MessageBoxResult.No;
                break;

            case MessageBoxButton.YesNoCancel:
                YesButton.Visibility = Visibility.Visible;
                NoButton.Visibility = Visibility.Visible;
                CancelButton.Visibility = Visibility.Visible;
                YesButton.IsDefault = true;
                CancelButton.IsCancel = true;
                Result = MessageBoxResult.Cancel;
                break;

            default:
                OkButton.Visibility = Visibility.Visible;
                OkButton.IsDefault = true;
                OkButton.IsCancel = true;
                Result = MessageBoxResult.OK;
                break;
        }
    }

    private void OnOkClick(object sender, RoutedEventArgs e)
    {
        Result = MessageBoxResult.OK;
        DialogResult = true;
        Close();
    }

    private void OnYesClick(object sender, RoutedEventArgs e)
    {
        Result = MessageBoxResult.Yes;
        DialogResult = true;
        Close();
    }

    private void OnNoClick(object sender, RoutedEventArgs e)
    {
        Result = MessageBoxResult.No;
        DialogResult = false;
        Close();
    }

    private void OnCancelClick(object sender, RoutedEventArgs e)
    {
        Result = MessageBoxResult.Cancel;
        DialogResult = false;
        Close();
    }

    private void OnCloseCaptionClick(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}

public static class AppMessageBox
{
    public static MessageBoxResult Show(
        string message,
        string title,
        MessageBoxButton buttons = MessageBoxButton.OK,
        MessageBoxImage image = MessageBoxImage.Information,
        Window? owner = null)
    {
        var resolvedOwner = owner ?? Application.Current?.Windows
            .OfType<Window>()
            .FirstOrDefault(w => w.IsVisible && w.IsActive)
            ?? Application.Current?.Windows.OfType<Window>().FirstOrDefault(w => w.IsVisible);

        var dialog = new MessageDialog(message, title, buttons, image);
        if (resolvedOwner is not null)
        {
            dialog.Owner = resolvedOwner;
            dialog.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        }
        else
        {
            dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }

        dialog.ShowDialog();
        return dialog.Result;
    }
}
