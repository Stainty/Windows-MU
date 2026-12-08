using System.Windows;
using ClipboardVault.Core.Vault;

namespace ClipboardVault.App.Views;

public partial class VaultUnlockWindow : Window
{
    private readonly IVaultKeyManager _vaultKeyManager;
    private bool _isBusy;

    public bool ResetRequested { get; private set; }

    public VaultUnlockWindow(IVaultKeyManager vaultKeyManager)
    {
        _vaultKeyManager = vaultKeyManager;
        InitializeComponent();
        Loaded += (_, _) => PasswordBoxInput.Focus();
        Closing += (_, e) =>
        {
            if (_isBusy)
            {
                e.Cancel = true;
            }
        };
    }

    private async void OnUnlockClick(object sender, RoutedEventArgs e)
    {
        HideError();

        string password = PasswordBoxInput.Password;
        if (string.IsNullOrEmpty(password))
        {
            ShowError("Введите пароль.");
            return;
        }

        SetBusy(true);
        try
        {
            VaultUnlockResult result = await Task.Run(() => _vaultKeyManager.TryUnlockWithPassword(password));
            if (result.Status == VaultUnlockStatus.Success)
            {
                DialogResult = true;
                Close();
                return;
            }

            ShowError(result.ErrorMessage ?? "Не удалось разблокировать хранилище.");
            PasswordBoxInput.SelectAll();
            PasswordBoxInput.Focus();
        }
        finally
        {
            SetBusy(false);
        }
    }

    private void OnResetVaultClick(object sender, RoutedEventArgs e)
    {
        bool confirmed = AppMessageBox.Confirm(
            "Сброс хранилища",
            "Восстановление забытого пароля и расшифровка старых данных невозможны.\n\n" +
            "Все сохранённые записи, файлы и ключ шифрования будут безвозвратно удалены, " +
            "после чего запустится первоначальная настройка нового хранилища.\n\n" +
            "Вы уверены, что хотите полностью сбросить хранилище?",
            confirmText: "Удалить и сбросить",
            cancelText: "Отмена",
            kind: AppMessageKind.Warning,
            isDangerConfirm: true,
            owner: this);

        if (!confirmed)
        {
            return;
        }

        try
        {
            _vaultKeyManager.ResetVault();
            ResetRequested = true;
            DialogResult = false;
            Close();
        }
        catch (Exception ex)
        {
            ShowError($"Не удалось сбросить хранилище: {ex.Message}");
        }
    }

    private void OnCancelClick(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private void SetBusy(bool busy)
    {
        _isBusy = busy;
        UnlockButton.IsEnabled = !busy;
        CancelButton.IsEnabled = !busy;
        CloseCaptionButton.IsEnabled = !busy;
        ResetButton.IsEnabled = !busy;
        PasswordBoxInput.IsEnabled = !busy;
        UnlockButton.Content = busy ? "Проверка..." : "Открыть";
    }

    private void ShowError(string message)
    {
        ErrorTextBlock.Text = message;
        ErrorTextBlock.Visibility = Visibility.Visible;
    }

    private void HideError()
    {
        ErrorTextBlock.Text = string.Empty;
        ErrorTextBlock.Visibility = Visibility.Collapsed;
    }
}
