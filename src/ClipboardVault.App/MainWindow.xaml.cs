using System.ComponentModel;
using System.Windows;
using ClipboardVault.Core.Vault;

namespace ClipboardVault.App;

/// <summary>
/// Главное окно состояния и управления приложением (скрывается в трей при закрытии).
/// </summary>
public partial class MainWindow : Window
{
    private Action? _openHistoryAction;

    public bool AllowClose { get; set; }

    public MainWindow()
    {
        InitializeComponent();
        Closing += OnWindowClosing;
    }

    public void ConfigureHandlers(Action openHistoryAction)
    {
        _openHistoryAction = openHistoryAction;
    }

    public void UpdateVaultStatus(bool isUnlocked, VaultProtectionMode? mode, int entryCount, string vaultPath)
    {
        string modeLabel = mode switch
        {
            VaultProtectionMode.DpapiCurrentUser => "без пароля (DPAPI)",
            VaultProtectionMode.Password => "с паролем (Argon2id)",
            _ => "не настроено"
        };

        string stateLabel = isUnlocked ? "разблокировано" : "заблокировано";
        VaultStatusTextBlock.Text = $"Хранилище: {stateLabel} • Режим: {modeLabel} • Записей: {entryCount}\nПуть: {vaultPath}";
    }

    private void OnOpenHistoryClick(object sender, RoutedEventArgs e)
    {
        _openHistoryAction?.Invoke();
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

    private void OnCloseClick(object sender, RoutedEventArgs e)
    {
        Close();
    }
}
