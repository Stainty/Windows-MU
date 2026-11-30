namespace ClipboardVault.Core.Vault;

/// <summary>
/// Результат попытки разблокировки хранилища.
/// </summary>
public sealed record VaultUnlockResult(
    VaultUnlockStatus Status,
    string? ErrorMessage = null);
