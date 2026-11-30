using System.ComponentModel;
using System.Windows;
using ClipboardVault.Core.Vault;

namespace ClipboardVault.App;

/// <summary>
/// Главное окно приложения (скрывается в трей при закрытии пользователем).
/// </summary>
public partial class MainWindow : Window
{
    public bool AllowClose { get; set; }

    public MainWindow()
    {
        InitializeComponent();
        StateChanged += OnWindowStateChanged;
        Closing += OnWindowClosing;
    }

    public void UpdateVaultStatus(bool isUnlocked, VaultProtectionMode? mode, string vaultPath)
    {
        string modeLabel = mode switch
        {
            VaultProtectionMode.DpapiCurrentUser => "без пароля (Windows DPAPI)",
            VaultProtectionMode.Password => "с паролем (Argon2id)",
            _ => "не настроено"
        };

        string stateLabel = isUnlocked ? "разблокировано" : "заблокировано";
        VaultStatusTextBlock.Text = $"Хранилище: {stateLabel}, режим: {modeLabel}\nПуть: {vaultPath}";
    }

    private void OnWindowStateChanged(object? sender, EventArgs e)
    {
        if (WindowState == WindowState.Maximized)
        {
            RootBorder.Margin = new Thickness(7);
            MaximizeButton.Content = "❐";
            MaximizeButton.ToolTip = "Восстановить";
        }
        else
        {
            RootBorder.Margin = new Thickness(0);
            MaximizeButton.Content = "□";
            MaximizeButton.ToolTip = "Развернуть";
        }
    }

    private void OnWindowClosing(object? sender, CancelEventArgs e)
    {
        if (!AllowClose)
        {
            e.Cancel = true;
            Hide();
        }
    }

    private void OnMinimizeClick(object sender, RoutedEventArgs e)
    {
        WindowState = WindowState.Minimized;
    }

    private void OnMaximizeRestoreClick(object sender, RoutedEventArgs e)
    {
        WindowState = WindowState == WindowState.Maximized
            ? WindowState.Normal
            : WindowState.Maximized;
    }

    private void OnCloseClick(object sender, RoutedEventArgs e)
    {
        Close();
    }
}
