using System.Windows;
using ClipboardVault.Core.Vault;

namespace ClipboardVault.App.Views;

public partial class VaultSetupWindow : Window
{
    private readonly IVaultKeyManager _vaultKeyManager;
    private bool _isBusy;

    public VaultSetupWindow(IVaultKeyManager vaultKeyManager)
    {
        _vaultKeyManager = vaultKeyManager;
        InitializeComponent();
        Closing += (_, e) =>
        {
            if (_isBusy)
            {
                e.Cancel = true;
            }
        };
    }

    private void OnModeChanged(object sender, RoutedEventArgs e)
    {
        if (PasswordFieldsPanel is null)
        {
            return;
        }

        bool isPassword = PasswordRadioButton.IsChecked == true;
        PasswordFieldsPanel.Visibility = isPassword ? Visibility.Visible : Visibility.Collapsed;
        HideError();

        if (isPassword)
        {
            PasswordBoxInput.Focus();
        }
    }

    private async void OnCreateClick(object sender, RoutedEventArgs e)
    {
        HideError();

        bool isPasswordMode = PasswordRadioButton.IsChecked == true;
        string password = PasswordBoxInput.Password;
        string confirm = ConfirmPasswordBoxInput.Password;

        if (isPasswordMode)
        {
            if (string.IsNullOrEmpty(password))
            {
                ShowError("Введите пароль для защиты хранилища.");
                return;
            }

            if (password.Length < 4)
            {
                ShowError("Пароль должен содержать не менее 4 символов.");
                return;
            }

            if (!string.Equals(password, confirm, StringComparison.Ordinal))
            {
                ShowError("Пароли не совпадают.");
                return;
            }
        }

        SetBusy(true);
        try
        {
            await Task.Run(() =>
            {
                if (isPasswordMode)
                {
                    _vaultKeyManager.InitializeWithPassword(password);
                }
                else
                {
                    _vaultKeyManager.InitializeWithDpapi();
                }
            });

            DialogResult = true;
            Close();
        }
        catch (Exception ex)
        {
            ShowError($"Не удалось создать хранилище: {ex.Message}");
        }
        finally
        {
            SetBusy(false);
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
        CreateButton.IsEnabled = !busy;
        CancelButton.IsEnabled = !busy;
        CloseCaptionButton.IsEnabled = !busy;
        DpapiRadioButton.IsEnabled = !busy;
        PasswordRadioButton.IsEnabled = !busy;
        PasswordBoxInput.IsEnabled = !busy;
        ConfirmPasswordBoxInput.IsEnabled = !busy;
        CreateButton.Content = busy ? "Создание..." : "Создать хранилище";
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
