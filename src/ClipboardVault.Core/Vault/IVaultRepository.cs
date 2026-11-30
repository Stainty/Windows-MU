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

    Task<IReadOnlyList<(StoredFileItem Item, string ContentHmac)>> StageAndEncryptFilesAsync(
        byte[] vaultKey,
        IReadOnlyList<string> sourceFilePaths,
        CancellationToken cancellationToken = default);

    void CommitStagedFileGroup(
        byte[] vaultKey,
        VaultManifest updatedManifest,
        IReadOnlyList<StoredFileItem> stagedItems);

    void DiscardStagedFiles(IReadOnlyList<StoredFileItem> stagedItems);

    string LoadTextContent(byte[] vaultKey, ClipboardEntry entry);

    Task<IReadOnlyList<string>> DecryptFileGroupToDirectoryAsync(
        byte[] vaultKey,
        ClipboardEntry entry,
        string targetDirectory,
        CancellationToken cancellationToken = default);

    void DeleteObjectFiles(IReadOnlyList<string> objectFileNames);

    void DeleteAllObjectFiles();

    void CleanupUnreferencedObjects(VaultManifest manifest);

    void CleanupOrphanTempFiles();
}
