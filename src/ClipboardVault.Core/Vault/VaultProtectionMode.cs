namespace ClipboardVault.Core.Vault;

/// <summary>
/// Режим защиты ключа хранилища.
/// </summary>
public enum VaultProtectionMode
{
    DpapiCurrentUser = 1,
    Password = 2
}
