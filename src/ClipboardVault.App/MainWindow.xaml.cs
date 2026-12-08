using System.ComponentModel;
using System.Windows;
using ClipboardVault.Core.Formatting;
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

        SaveHotkeyHintTextBlock.Text = $"• {settings.SaveClipboardHotkey.DisplayName} — скопировать выделение и сохранить в историю";
        PasteHotkeyHintTextBlock.Text = $"• {settings.PasteLatestHotkey.DisplayName} — вставить последнюю сохранённую запись";
        HistoryHotkeyHintTextBlock.Text = $"• {settings.OpenHistoryHotkey.DisplayName} — открыть окно истории для выбора и вставки";
        QuickHotkeyHintTextBlock.Text = $"• {settings.QuickClipboardHotkey.DisplayName} — быстрый буфер обмена (возле курсора)";

        VaultStatusTextBlock.Text =
            $"Хранилище: {stateLabel} • Режим: {modeLabel} • Записей: {entryCount}\n" +
            $"Объём: {ByteSizeFormatter.Format(usage.UsedBytes)} / {ByteSizeFormatter.Format(usage.LimitBytes)} (свободно: {ByteSizeFormatter.Format(usage.FreeBytes)}){overLimitNote}\n" +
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
