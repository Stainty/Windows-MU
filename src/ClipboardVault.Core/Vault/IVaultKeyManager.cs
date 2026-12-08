namespace ClipboardVault.Core.Vault;

/// <summary>
/// Управление созданием, разблокировкой, блокировкой и сбросом ключа хранилища.
/// </summary>
public interface IVaultKeyManager : IDisposable
{
    bool IsVaultInitialized { get; }
    bool IsUnlocked { get; }
    VaultProtectionMode? ProtectionMode { get; }

    bool TryGetProtectionMode(out VaultProtectionMode? mode, out bool isIoError);

    void InitializeWithDpapi();

    void InitializeWithPassword(string password);

    VaultUnlockResult TryUnlockWithDpapi();

    VaultUnlockResult TryUnlockWithPassword(string password);

    VaultUnlockResult ChangePassword(string oldPassword, string newPassword);

    VaultUnlockResult EnablePasswordProtection(string newPassword);

    void Lock();

    void ResetVault();

    byte[] GetVaultKeyCopy();
}
