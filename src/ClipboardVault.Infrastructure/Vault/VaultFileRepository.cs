using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ClipboardVault.Core.History;
using ClipboardVault.Core.Vault;

namespace ClipboardVault.Infrastructure.Vault;

/// <summary>
/// Атомарное файловое хранилище зашифрованного манифеста и объектов записей.
/// </summary>
public sealed class VaultFileRepository : IVaultRepository
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false
    };

    private readonly IVaultCrypto _crypto;

    public VaultFileRepository(IVaultCrypto crypto)
    {
        _crypto = crypto;
    }

    public VaultManifest LoadManifest(byte[] vaultKey)
    {
        if (!File.Exists(VaultStoragePaths.ManifestPath))
        {
            return new VaultManifest();
        }

        byte[] encrypted = File.ReadAllBytes(VaultStoragePaths.ManifestPath);
        byte[] plaintext = _crypto.DecryptManifest(vaultKey, encrypted);
        try
        {
            return JsonSerializer.Deserialize<VaultManifest>(plaintext, JsonOptions)
                ?? throw new InvalidDataException("Манифест хранилища пуст или повреждён.");
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
        }
    }

    public void SaveManifest(byte[] vaultKey, VaultManifest updatedManifest)
    {
        VaultStoragePaths.EnsureVaultDirectoriesCreated();

        string manifestTempPath = VaultStoragePaths.ManifestPath + ".tmp";
        byte[] manifestJson = JsonSerializer.SerializeToUtf8Bytes(updatedManifest, JsonOptions);
        byte[] encryptedManifest;
        try
        {
            encryptedManifest = _crypto.EncryptManifest(vaultKey, manifestJson);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(manifestJson);
        }

        try
        {
            WriteFileAtomically(manifestTempPath, VaultStoragePaths.ManifestPath, encryptedManifest);
        }
        catch
        {
            TryDeleteFile(manifestTempPath);
            throw;
        }
    }

    public void SaveTextEntry(byte[] vaultKey, VaultManifest updatedManifest, ClipboardEntry newEntry, string text)
    {
        VaultStoragePaths.EnsureVaultDirectoriesCreated();

        string objectPath = Path.Combine(VaultStoragePaths.ObjectsDirectory, newEntry.ObjectFileName);
        string objectTempPath = objectPath + ".tmp";
        string manifestTempPath = VaultStoragePaths.ManifestPath + ".tmp";

        byte[] plaintext = Encoding.UTF8.GetBytes(text);
        byte[] encryptedObject;
        try
        {
            encryptedObject = _crypto.EncryptObject(vaultKey, newEntry.Id, plaintext);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
        }

        byte[] manifestJson = JsonSerializer.SerializeToUtf8Bytes(updatedManifest, JsonOptions);
        byte[] encryptedManifest;
        try
        {
            encryptedManifest = _crypto.EncryptManifest(vaultKey, manifestJson);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(manifestJson);
        }

        try
        {
            WriteFileAtomically(objectTempPath, objectPath, encryptedObject);
            WriteFileAtomically(manifestTempPath, VaultStoragePaths.ManifestPath, encryptedManifest);
        }
        catch
        {
            TryDeleteFile(objectTempPath);
            TryDeleteFile(manifestTempPath);
            TryDeleteFile(objectPath);
            throw;
        }
    }

    public async Task<IReadOnlyList<(StoredFileItem Item, string ContentHmac)>> StageAndEncryptFilesAsync(
        byte[] vaultKey,
        IReadOnlyList<string> sourceFilePaths,
        CancellationToken cancellationToken = default)
    {
        VaultStoragePaths.EnsureVaultDirectoriesCreated();

        var staged = new List<(StoredFileItem Item, string ContentHmac)>(sourceFilePaths.Count);
        try
        {
            foreach (string sourcePath in sourceFilePaths)
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (!File.Exists(sourcePath))
                {
                    throw new FileNotFoundException($"Файл недоступен или был удалён: {Path.GetFileName(sourcePath)}");
                }

                Guid objectId = Guid.NewGuid();
                string objectFileName = $"{objectId:N}.enc";
                string objectTempPath = Path.Combine(VaultStoragePaths.ObjectsDirectory, objectFileName + ".tmp");

                long fileSize;
                string contentHmac;

                await using (var sourceStream = new FileStream(
                    sourcePath,
                    FileMode.Open,
                    FileAccess.Read,
                    FileShare.ReadWrite,
                    bufferSize: 64 * 1024,
                    useAsync: true))
                {
                    fileSize = sourceStream.Length;

                    await using var destStream = new FileStream(
                        objectTempPath,
                        FileMode.Create,
                        FileAccess.Write,
                        FileShare.None,
                        bufferSize: 64 * 1024,
                        useAsync: true);

                    contentHmac = await _crypto.EncryptFileStreamAsync(
                        vaultKey,
                        objectId,
                        sourceStream,
                        destStream,
                        cancellationToken).ConfigureAwait(false);

                    await destStream.FlushAsync(cancellationToken).ConfigureAwait(false);
                }

                var item = new StoredFileItem
                {
                    ObjectId = objectId,
                    FileName = Path.GetFileName(sourcePath),
                    SizeBytes = fileSize,
                    ObjectFileName = objectFileName
                };

                staged.Add((item, contentHmac));
            }

            return staged;
        }
        catch
        {
            DiscardStagedFiles(staged.Select(s => s.Item).ToList());
            throw;
        }
    }

    public void CommitStagedFileGroup(
        byte[] vaultKey,
        VaultManifest updatedManifest,
        IReadOnlyList<StoredFileItem> stagedItems)
    {
        var movedPaths = new List<string>(stagedItems.Count);
        try
        {
            foreach (StoredFileItem item in stagedItems)
            {
                string objectPath = Path.Combine(VaultStoragePaths.ObjectsDirectory, item.ObjectFileName);
                string tempPath = objectPath + ".tmp";
                File.Move(tempPath, objectPath, overwrite: true);
                movedPaths.Add(objectPath);
            }

            SaveManifest(vaultKey, updatedManifest);
        }
        catch
        {
            DiscardStagedFiles(stagedItems);
            foreach (string moved in movedPaths)
            {
                TryDeleteFile(moved);
            }

            throw;
        }
    }

    public void DiscardStagedFiles(IReadOnlyList<StoredFileItem> stagedItems)
    {
        foreach (StoredFileItem item in stagedItems)
        {
            string tempPath = Path.Combine(VaultStoragePaths.ObjectsDirectory, item.ObjectFileName + ".tmp");
            TryDeleteFile(tempPath);
        }
    }

    public string LoadTextContent(byte[] vaultKey, ClipboardEntry entry)
    {
        string objectPath = Path.Combine(VaultStoragePaths.ObjectsDirectory, entry.ObjectFileName);
        if (!File.Exists(objectPath))
        {
            throw new FileNotFoundException("Зашифрованный файл записи не найден.", entry.ObjectFileName);
        }

        byte[] encrypted = File.ReadAllBytes(objectPath);
        byte[] plaintext = _crypto.DecryptObject(vaultKey, entry.Id, encrypted);
        try
        {
            return Encoding.UTF8.GetString(plaintext);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
        }
    }

    public async Task<IReadOnlyList<string>> DecryptFileGroupToDirectoryAsync(
        byte[] vaultKey,
        ClipboardEntry entry,
        string targetDirectory,
        CancellationToken cancellationToken = default)
    {
        var resultPaths = new List<string>(entry.Files.Count);
        var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (StoredFileItem item in entry.Files)
        {
            cancellationToken.ThrowIfCancellationRequested();

            string objectPath = Path.Combine(VaultStoragePaths.ObjectsDirectory, item.ObjectFileName);
            if (!File.Exists(objectPath))
            {
                throw new FileNotFoundException("Зашифрованный файл из группы не найден в хранилище.", item.FileName);
            }

            string safeName = Path.GetFileName(item.FileName);
            if (string.IsNullOrWhiteSpace(safeName))
            {
                safeName = $"{item.ObjectId:N}.bin";
            }

            string uniqueName = EnsureUniqueFileName(safeName, usedNames);
            string destPath = Path.Combine(targetDirectory, uniqueName);

            await using var sourceStream = new FileStream(
                objectPath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                bufferSize: 64 * 1024,
                useAsync: true);

            await using var destStream = new FileStream(
                destPath,
                FileMode.Create,
                FileAccess.Write,
                FileShare.None,
                bufferSize: 64 * 1024,
                useAsync: true);

            await _crypto.DecryptFileStreamAsync(
                vaultKey,
                item.ObjectId,
                sourceStream,
                destStream,
                cancellationToken).ConfigureAwait(false);

            await destStream.FlushAsync(cancellationToken).ConfigureAwait(false);
            resultPaths.Add(destPath);
        }

        return resultPaths;
    }

    private static string EnsureUniqueFileName(string fileName, HashSet<string> usedNames)
    {
        if (usedNames.Add(fileName))
        {
            return fileName;
        }

        string stem = Path.GetFileNameWithoutExtension(fileName);
        string ext = Path.GetExtension(fileName);
        int counter = 2;
        while (true)
        {
            string candidate = $"{stem} ({counter}){ext}";
            if (usedNames.Add(candidate))
            {
                return candidate;
            }

            counter++;
        }
    }

    public void DeleteObjectFiles(IReadOnlyList<string> objectFileNames)
    {
        foreach (string fileName in objectFileNames)
        {
            if (string.IsNullOrWhiteSpace(fileName))
            {
                continue;
            }

            string objectPath = Path.Combine(VaultStoragePaths.ObjectsDirectory, fileName);
            TryDeleteFile(objectPath);
        }
    }

    public void DeleteAllObjectFiles()
    {
        if (!Directory.Exists(VaultStoragePaths.ObjectsDirectory))
        {
            return;
        }

        foreach (string file in Directory.EnumerateFiles(VaultStoragePaths.ObjectsDirectory))
        {
            TryDeleteFile(file);
        }
    }

    public void CleanupUnreferencedObjects(VaultManifest manifest)
    {
        if (!Directory.Exists(VaultStoragePaths.ObjectsDirectory))
        {
            return;
        }

        var referenced = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (ClipboardEntry entry in manifest.Entries)
        {
            if (entry.Type == ClipboardEntryType.FileGroup)
            {
                foreach (StoredFileItem file in entry.Files)
                {
                    if (!string.IsNullOrWhiteSpace(file.ObjectFileName))
                    {
                        referenced.Add(file.ObjectFileName);
                    }
                }
            }
            else if (!string.IsNullOrWhiteSpace(entry.ObjectFileName))
            {
                referenced.Add(entry.ObjectFileName);
            }
        }

        foreach (string filePath in Directory.EnumerateFiles(VaultStoragePaths.ObjectsDirectory, "*.enc"))
        {
            string fileName = Path.GetFileName(filePath);
            if (!referenced.Contains(fileName))
            {
                TryDeleteFile(filePath);
            }
        }
    }

    public void CleanupOrphanTempFiles()
    {
        if (Directory.Exists(VaultStoragePaths.VaultDirectory))
        {
            foreach (string tmp in Directory.EnumerateFiles(VaultStoragePaths.VaultDirectory, "*.tmp"))
            {
                TryDeleteFile(tmp);
            }
        }

        if (Directory.Exists(VaultStoragePaths.ObjectsDirectory))
        {
            foreach (string tmp in Directory.EnumerateFiles(VaultStoragePaths.ObjectsDirectory, "*.tmp"))
            {
                TryDeleteFile(tmp);
            }
        }
    }

    private static void WriteFileAtomically(string tempPath, string targetPath, byte[] data)
    {
        using (var fs = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            fs.Write(data, 0, data.Length);
            fs.Flush(flushToDisk: true);
        }

        File.Move(tempPath, targetPath, overwrite: true);
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // Очистка временных файлов в режиме best-effort.
        }
    }
}
