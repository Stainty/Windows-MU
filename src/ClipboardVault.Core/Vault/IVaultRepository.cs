using ClipboardVault.Core.History;

namespace ClipboardVault.Core.Vault;

/// <summary>
/// Атомарное чтение и запись зашифрованного манифеста и объектов истории.
/// </summary>
public interface IVaultRepository
{
    VaultManifest LoadManifest(byte[] vaultKey);

    void SaveManifest(byte[] vaultKey, VaultManifest updatedManifest);

    void SaveTextEntry(byte[] vaultKey, VaultManifest updatedManifest, ClipboardEntry newEntry, string text);

    string LoadTextContent(byte[] vaultKey, ClipboardEntry entry);

    void CleanupOrphanTempFiles();
}
