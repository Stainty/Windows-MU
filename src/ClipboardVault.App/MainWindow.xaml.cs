using System.ComponentModel;
using System.Windows;
using ClipboardVault.Core.History;
using ClipboardVault.Core.Settings;
using ClipboardVault.Core.Vault;

namespace ClipboardVault.App;

/// <summary>
/// Главное окно состояния и управления приложением (скрывается в трей при закрытии).
/// </summary>
public partial class MainWindow : Window
{
    private Action? _openHistoryAction;
    private Action? _openSettingsAction;

    public bool AllowClose { get; set; }

    public MainWindow()
    {
        InitializeComponent();
        Closing += OnWindowClosing;
    }

    public void ConfigureHandlers(Action openHistoryAction, Action openSettingsAction)
    {
        _openHistoryAction = openHistoryAction;
        _openSettingsAction = openSettingsAction;
    }

    public void UpdateVaultStatus(
        bool isUnlocked,
        VaultProtectionMode? mode,
        int entryCount,
        StorageUsageInfo usage,
        AppSettings settings,
        string vaultPath)
    {
        string modeLabel = mode switch
        {
            VaultProtectionMode.DpapiCurrentUser => "без пароля (DPAPI)",
            VaultProtectionMode.Password => "с паролем (Argon2id)",
            _ => "не настроено"
        };

        string stateLabel = isUnlocked ? "разблокировано" : "заблокировано";
        string overLimitNote = usage.IsPinnedOverLimit ? " [ПРЕВЫШЕН ЛИМИТ ЗАКРЕПЛЁННЫМИ]" : string.Empty;

        VaultStatusTextBlock.Text =
            $"Хранилище: {stateLabel} • Режим: {modeLabel} • Записей: {entryCount}\n" +
            $"Объём: {FormatBytes(usage.UsedBytes)} / {FormatBytes(usage.LimitBytes)} (свободно: {FormatBytes(usage.FreeBytes)}){overLimitNote}\n" +
            $"Клавиши: {settings.SaveClipboardHotkey.DisplayName} / {settings.PasteLatestHotkey.DisplayName} / {settings.OpenHistoryHotkey.DisplayName} / {settings.QuickClipboardHotkey.DisplayName}\n" +
            $"Путь: {vaultPath}";
    }

    private void OnOpenHistoryClick(object sender, RoutedEventArgs e)
    {
        _openHistoryAction?.Invoke();
    }

    private void OnOpenSettingsClick(object sender, RoutedEventArgs e)
    {
        _openSettingsAction?.Invoke();
    }

    private static string FormatBytes(long bytes)
    {
        if (bytes < 1024)
        {
            return $"{bytes} Б";
        }

        double kb = bytes / 1024.0;
        return kb < 1024 ? $"{kb:F1} КБ" : $"{kb / 1024.0:F2} МБ";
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
