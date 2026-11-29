using System.Windows;
using MessageBox = System.Windows.MessageBox;

namespace DesktopPresets.App.Views;

/// <summary>
/// Простой диалог ввода названия пресета.
/// </summary>
public partial class TextPromptDialog : Window
{
    public string ResultText { get; private set; } = string.Empty;

    public TextPromptDialog(string title, string prompt, string initialValue = "")
    {
        InitializeComponent();
        Title = title;
        PromptLabel.Text = prompt;
        InputTextBox.Text = initialValue;
        Loaded += (_, _) =>
        {
            InputTextBox.Focus();
            InputTextBox.SelectAll();
        };
    }

    private void OnOkClick(object sender, RoutedEventArgs e)
    {
        var value = InputTextBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(value))
        {
            MessageBox.Show(
                "Название не может быть пустым.",
                Title,
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            InputTextBox.Focus();
            return;
        }

        ResultText = value;
        DialogResult = true;
        Close();
    }
}
