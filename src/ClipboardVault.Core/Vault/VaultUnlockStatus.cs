namespace ClipboardVault.Core.Vault;

/// <summary>
/// Статус попытки разблокировки хранилища.
/// </summary>
public enum VaultUnlockStatus
{
    Success = 0,
    InvalidPassword = 1,
    CorruptedVault = 2,
    NotInitialized = 3,
    IoError = 4
}
