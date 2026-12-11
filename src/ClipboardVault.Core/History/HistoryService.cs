using System.Security.Cryptography;
using System.Text;
using ClipboardVault.Core.Services;
using ClipboardVault.Core.Settings;
using ClipboardVault.Core.Vault;

namespace ClipboardVault.Core.History;

public sealed record SaveEntryResult(ClipboardEntry Entry, bool MovedExistingToTop);

/// <summary>
/// Бизнес-логика истории буфера обмена (создание, загрузка, дедупликация, квоты, потокобезопасность).
/// </summary>
public sealed class HistoryService : IDisposable
{
    private const int MaxPreviewLength = 140;
    private static readonly byte[] ContentHashHkdfInfo = Encoding.UTF8.GetBytes("ClipboardVault.ContentHashKey.v1");

    private readonly IVaultKeyManager _keyManager;
    private readonly IVaultRepository _repository;
    private readonly IDiagnosticLogger? _logger;
    private readonly SemaphoreSlim _syncLock = new(1, 1);

    private VaultManifest _manifest = new();
    private bool _isLoaded;
    private long _sessionEpoch;
    private long _maxStorageBytes = AppSettings.DefaultMaxStorageBytes;

    public HistoryService(
        IVaultKeyManager keyManager,
        IVaultRepository repository,
        IDiagnosticLogger? logger = null)
    {
        _keyManager = keyManager;
        _repository = repository;
        _logger = logger;
    }

    public void SetStorageLimitBytes(long limitBytes)
    {
        _syncLock.Wait();
        try
        {
            _maxStorageBytes = Math.Max(AppSettings.MinMaxStorageBytes, limitBytes);
        }
        finally
        {
            _syncLock.Release();
        }
    }

    public StorageUsageInfo GetStorageUsage()
    {
        _syncLock.Wait();
        try
        {
            long used = _manifest.Entries.Sum(e => e.PayloadSizeBytes);
            long pinned = _manifest.Entries.Where(e => e.IsPinned).Sum(e => e.PayloadSizeBytes);
            return new StorageUsageInfo(used, pinned, _maxStorageBytes);
        }
        finally
        {
            _syncLock.Release();
        }
    }

    public IReadOnlyList<ClipboardEntry> Entries
    {
        get
        {
            _syncLock.Wait();
            try
            {
                return _manifest.Entries
                    .OrderByDescending(e => e.CreatedAtUtc)
                    .ToList();
            }
            finally
            {
                _syncLock.Release();
            }
        }
    }

    public async Task<IReadOnlyList<ClipboardEntry>> SearchAsync(
        string? query,
        CancellationToken cancellationToken = default)
    {
        List<ClipboardEntry> snapshot;
        byte[] vaultKey;

        await _syncLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            EnsureLoadedCore();
            if (string.IsNullOrWhiteSpace(query))
            {
                return _manifest.Entries
                    .OrderByDescending(e => e.CreatedAtUtc)
                    .ToList();
            }

            snapshot = _manifest.Entries
                .OrderByDescending(e => e.CreatedAtUtc)
                .ToList();
            vaultKey = _keyManager.GetVaultKeyCopy();
        }
        finally
        {
            _syncLock.Release();
        }

        string term = query.Trim();
        return await Task.Run(() =>
        {
            try
            {
                var results = new List<ClipboardEntry>();
                foreach (ClipboardEntry entry in snapshot)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    if (entry.Type == ClipboardEntryType.FileGroup)
                    {
                        if (entry.Files.Any(f => f.FileName.Contains(term, StringComparison.OrdinalIgnoreCase)) ||
                            entry.PreviewText.Contains(term, StringComparison.OrdinalIgnoreCase))
                        {
                            results.Add(entry);
                        }

                        continue;
                    }

                    if (entry.PreviewText.Contains(term, StringComparison.OrdinalIgnoreCase))
                    {
                        results.Add(entry);
                        continue;
                    }

                    try
                    {
                        string fullText = _repository.LoadTextContent(vaultKey, entry);
                        if (fullText.Contains(term, StringComparison.OrdinalIgnoreCase))
                        {
                            results.Add(entry);
                        }
                    }
                    catch (Exception ex)
                    {
                        _logger?.LogError("history-search-decrypt", ex);
                    }
                }

                return (IReadOnlyList<ClipboardEntry>)results;
            }
            finally
            {
                CryptographicOperations.ZeroMemory(vaultKey);
            }
        }, cancellationToken).ConfigureAwait(false);
    }

    public bool IsLoaded
    {
        get
        {
            _syncLock.Wait();
            try
            {
                return _isLoaded;
            }
            finally
            {
                _syncLock.Release();
            }
        }
    }

    public void Load()
    {
        _syncLock.Wait();
        try
        {
            if (_isLoaded)
            {
                return;
            }

            LoadCore();
        }
        finally
        {
            _syncLock.Release();
        }
    }

    public void ClearInMemory()
    {
        _syncLock.Wait();
        try
        {
            _sessionEpoch++;
            _manifest = new VaultManifest();
            _isLoaded = false;
        }
        finally
        {
            _syncLock.Release();
        }
    }

    public SaveEntryResult SaveText(string text)
    {
        _syncLock.Wait();
        try
        {
            EnsureLoadedCore();

            byte[] vaultKey = _keyManager.GetVaultKeyCopy();
            try
            {
                string contentHash = ComputeTextContentHash(vaultKey, text);
                ClipboardEntry? existing = _manifest.Entries.FirstOrDefault(e =>
                    e.Type == ClipboardEntryType.Text &&
                    !string.IsNullOrEmpty(e.ContentHash) &&
                    string.Equals(e.ContentHash, contentHash, StringComparison.Ordinal));

                if (existing is not null)
                {
                    EnsurePinnedNotOverLimit();
                    DateTimeOffset previousTimestamp = existing.CreatedAtUtc;
                    existing.CreatedAtUtc = DateTimeOffset.UtcNow;

                    try
                    {
                        _repository.SaveManifest(vaultKey, _manifest);
                    }
                    catch
                    {
                        existing.CreatedAtUtc = previousTimestamp;
                        throw;
                    }

                    return new SaveEntryResult(existing, MovedExistingToTop: true);
                }

                long utf8Size = Encoding.UTF8.GetByteCount(text);
                IReadOnlyList<ClipboardEntry> evicted = PlanEvictionOrThrow(utf8Size);

                Guid id = Guid.NewGuid();
                var entry = new ClipboardEntry
                {
                    Id = id,
                    Type = ClipboardEntryType.Text,
                    CreatedAtUtc = DateTimeOffset.UtcNow,
                    PayloadSizeBytes = utf8Size,
                    IsPinned = false,
                    PreviewText = BuildPreview(text),
                    ObjectFileName = $"{id:N}.enc",
                    ContentHash = contentHash
                };

                var evictedIds = evicted.Select(e => e.Id).ToHashSet();
                var updatedEntries = _manifest.Entries.Where(e => !evictedIds.Contains(e.Id)).ToList();
                updatedEntries.Add(entry);

                var updatedManifest = new VaultManifest
                {
                    Version = _manifest.Version,
                    Entries = updatedEntries
                };

                _repository.SaveTextEntry(vaultKey, updatedManifest, entry, text);
                _manifest = updatedManifest;
                DeleteEvictedObjectFiles(evicted);
                return new SaveEntryResult(entry, MovedExistingToTop: false);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(vaultKey);
            }
        }
        finally
        {
            _syncLock.Release();
        }
    }

    public async Task<SaveEntryResult> SaveFileGroupAsync(
        IReadOnlyList<string> sourceFilePaths,
        CancellationToken cancellationToken = default)
    {
        long capturedEpoch;
        byte[] stagingKey;

        await _syncLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            EnsureLoadedCore();
            EnsurePinnedNotOverLimit();
            capturedEpoch = _sessionEpoch;
            stagingKey = _keyManager.GetVaultKeyCopy();
        }
        finally
        {
            _syncLock.Release();
        }

        IReadOnlyList<(StoredFileItem Item, string ContentHmac)>? staged = null;
        string groupHash;
        try
        {
            staged = await _repository.StageAndEncryptFilesAsync(stagingKey, sourceFilePaths, cancellationToken)
                .ConfigureAwait(false);
            groupHash = ComputeFileGroupContentHash(stagingKey, staged);
        }
        catch
        {
            if (staged is not null)
            {
                _repository.DiscardStagedFiles(staged.Select(s => s.Item).ToList());
            }

            CryptographicOperations.ZeroMemory(stagingKey);
            throw;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(stagingKey);
        }

        var items = staged.Select(s => s.Item).ToList();

        await _syncLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_sessionEpoch != capturedEpoch || !_keyManager.IsUnlocked)
            {
                _repository.DiscardStagedFiles(items);
                throw new OperationCanceledException("Хранилище было заблокировано во время сохранения файлов.");
            }

            byte[] vaultKey = _keyManager.GetVaultKeyCopy();
            try
            {
                ClipboardEntry? existing = _manifest.Entries.FirstOrDefault(e =>
                    e.Type == ClipboardEntryType.FileGroup &&
                    !string.IsNullOrEmpty(e.ContentHash) &&
                    string.Equals(e.ContentHash, groupHash, StringComparison.Ordinal));

                if (existing is not null)
                {
                    _repository.DiscardStagedFiles(items);
                    DateTimeOffset previousTimestamp = existing.CreatedAtUtc;
                    existing.CreatedAtUtc = DateTimeOffset.UtcNow;

                    try
                    {
                        _repository.SaveManifest(vaultKey, _manifest);
                    }
                    catch
                    {
                        existing.CreatedAtUtc = previousTimestamp;
                        throw;
                    }

                    return new SaveEntryResult(existing, MovedExistingToTop: true);
                }

                long totalSize = items.Sum(i => i.SizeBytes);
                IReadOnlyList<ClipboardEntry> evicted = PlanEvictionOrThrow(totalSize);

                var entry = new ClipboardEntry
                {
                    Id = Guid.NewGuid(),
                    Type = ClipboardEntryType.FileGroup,
                    CreatedAtUtc = DateTimeOffset.UtcNow,
                    PayloadSizeBytes = totalSize,
                    IsPinned = false,
                    PreviewText = BuildFileGroupPreview(items),
                    ContentHash = groupHash,
                    Files = items
                };

                var evictedIds = evicted.Select(e => e.Id).ToHashSet();
                var updatedEntries = _manifest.Entries.Where(e => !evictedIds.Contains(e.Id)).ToList();
                updatedEntries.Add(entry);

                var updatedManifest = new VaultManifest
                {
                    Version = _manifest.Version,
                    Entries = updatedEntries
                };

                _repository.CommitStagedFileGroup(vaultKey, updatedManifest, items);
                _manifest = updatedManifest;
                DeleteEvictedObjectFiles(evicted);
                return new SaveEntryResult(entry, MovedExistingToTop: false);
            }
            catch
            {
                _repository.DiscardStagedFiles(items);
                throw;
            }
            finally
            {
                CryptographicOperations.ZeroMemory(vaultKey);
            }
        }
        finally
        {
            _syncLock.Release();
        }
    }

    public ClipboardEntry UpdateText(Guid entryId, string newText)
    {
        _syncLock.Wait();
        try
        {
            EnsureLoadedCore();

            ClipboardEntry existing = _manifest.Entries.FirstOrDefault(e => e.Id == entryId)
                ?? throw new InvalidOperationException("Запись не найдена в истории.");

            if (existing.Type != ClipboardEntryType.Text)
            {
                throw new InvalidOperationException("Редактирование поддерживается только для текстовых записей.");
            }

            byte[] vaultKey = _keyManager.GetVaultKeyCopy();
            try
            {
                long newSize = Encoding.UTF8.GetByteCount(newText);
                IReadOnlyList<ClipboardEntry> evicted = PlanEvictionOrThrow(
                    newSize,
                    excludeEntryId: entryId,
                    countExcludedAsPinned: existing.IsPinned);

                string newHash = ComputeTextContentHash(vaultKey, newText);
                string newPreview = BuildPreview(newText);
                string oldObjectFileName = existing.ObjectFileName;
                string newObjectFileName = $"{Guid.NewGuid():N}.enc";

                var updatedEntry = new ClipboardEntry
                {
                    Id = existing.Id,
                    Type = ClipboardEntryType.Text,
                    CreatedAtUtc = existing.CreatedAtUtc,
                    PayloadSizeBytes = newSize,
                    IsPinned = existing.IsPinned,
                    PreviewText = newPreview,
                    ObjectFileName = newObjectFileName,
                    ContentHash = newHash
                };

                var evictedIds = evicted.Select(e => e.Id).ToHashSet();
                var updatedManifest = new VaultManifest
                {
                    Version = _manifest.Version,
                    Entries = _manifest.Entries
                        .Where(e => !evictedIds.Contains(e.Id))
                        .Select(e => e.Id == entryId ? updatedEntry : e)
                        .ToList()
                };

                // Сохраняем под новым именем объекта; при ошибке оригинал oldObjectFileName не пострадает.
                _repository.SaveTextEntry(vaultKey, updatedManifest, updatedEntry, newText);
                _manifest = updatedManifest;

                if (!string.IsNullOrWhiteSpace(oldObjectFileName) &&
                    !string.Equals(oldObjectFileName, newObjectFileName, StringComparison.OrdinalIgnoreCase))
                {
                    _repository.DeleteObjectFiles(new[] { oldObjectFileName });
                }

                DeleteEvictedObjectFiles(evicted);
                return updatedEntry;
            }
            finally
            {
                CryptographicOperations.ZeroMemory(vaultKey);
            }
        }
        finally
        {
            _syncLock.Release();
        }
    }

    public ClipboardEntry TogglePin(Guid entryId)
    {
        _syncLock.Wait();
        try
        {
            EnsureLoadedCore();

            ClipboardEntry existing = _manifest.Entries.FirstOrDefault(e => e.Id == entryId)
                ?? throw new InvalidOperationException("Запись не найдена в истории.");

            byte[] vaultKey = _keyManager.GetVaultKeyCopy();
            try
            {
                bool previous = existing.IsPinned;
                existing.IsPinned = !previous;

                try
                {
                    _repository.SaveManifest(vaultKey, _manifest);
                    return existing;
                }
                catch
                {
                    existing.IsPinned = previous;
                    throw;
                }
            }
            finally
            {
                CryptographicOperations.ZeroMemory(vaultKey);
            }
        }
        finally
        {
            _syncLock.Release();
        }
    }

    public void DeleteEntry(Guid entryId)
    {
        _syncLock.Wait();
        try
        {
            EnsureLoadedCore();

            ClipboardEntry? target = _manifest.Entries.FirstOrDefault(e => e.Id == entryId);
            if (target is null)
            {
                return;
            }

            byte[] vaultKey = _keyManager.GetVaultKeyCopy();
            try
            {
                var updatedManifest = new VaultManifest
                {
                    Version = _manifest.Version,
                    Entries = _manifest.Entries.Where(e => e.Id != entryId).ToList()
                };

                _repository.SaveManifest(vaultKey, updatedManifest);
                _manifest = updatedManifest;

                var objectFiles = target.Type == ClipboardEntryType.FileGroup
                    ? target.Files.Select(f => f.ObjectFileName).ToList()
                    : new List<string> { target.ObjectFileName };

                _repository.DeleteObjectFiles(objectFiles);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(vaultKey);
            }
        }
        finally
        {
            _syncLock.Release();
        }
    }

    public void ClearAll()
    {
        _syncLock.Wait();
        try
        {
            EnsureLoadedCore();

            byte[] vaultKey = _keyManager.GetVaultKeyCopy();
            try
            {
                var emptyManifest = new VaultManifest
                {
                    Version = _manifest.Version,
                    Entries = new List<ClipboardEntry>()
                };

                _repository.SaveManifest(vaultKey, emptyManifest);
                _manifest = emptyManifest;
                _sessionEpoch++;
                _repository.DeleteAllObjectFiles();
            }
            finally
            {
                CryptographicOperations.ZeroMemory(vaultKey);
            }
        }
        finally
        {
            _syncLock.Release();
        }
    }

    public ClipboardEntry? GetLatestEntry()
    {
        _syncLock.Wait();
        try
        {
            EnsureLoadedCore();
            return _manifest.Entries
                .OrderByDescending(e => e.CreatedAtUtc)
                .FirstOrDefault();
        }
        finally
        {
            _syncLock.Release();
        }
    }

    public string LoadTextContent(ClipboardEntry entry)
    {
        byte[] vaultKey;
        _syncLock.Wait();
        try
        {
            EnsureLoadedCore();
            vaultKey = _keyManager.GetVaultKeyCopy();
        }
        finally
        {
            _syncLock.Release();
        }

        try
        {
            return _repository.LoadTextContent(vaultKey, entry);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(vaultKey);
        }
    }

    public async Task<IReadOnlyList<string>> DecryptFileGroupToDirectoryAsync(
        ClipboardEntry entry,
        string targetDirectory,
        CancellationToken cancellationToken = default)
    {
        byte[] vaultKey;
        await _syncLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            EnsureLoadedCore();
            vaultKey = _keyManager.GetVaultKeyCopy();
        }
        finally
        {
            _syncLock.Release();
        }

        try
        {
            return await _repository.DecryptFileGroupToDirectoryAsync(
                vaultKey,
                entry,
                targetDirectory,
                cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(vaultKey);
        }
    }

    private void LoadCore()
    {
        byte[] vaultKey = _keyManager.GetVaultKeyCopy();
        try
        {
            _repository.CleanupOrphanTempFiles();
            _manifest = _repository.LoadManifest(vaultKey);
            _repository.CleanupUnreferencedObjects(_manifest);
            _isLoaded = true;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(vaultKey);
        }
    }

    private void EnsureLoadedCore()
    {
        if (!_isLoaded)
        {
            LoadCore();
        }
    }

    private void EnsurePinnedNotOverLimit()
    {
        long pinnedBytes = _manifest.Entries.Where(e => e.IsPinned).Sum(e => e.PayloadSizeBytes);
        if (pinnedBytes > _maxStorageBytes)
        {
            throw new InvalidOperationException(
                "Закреплённые записи превышают установленный лимит хранилища. Увеличьте лимит в настройках или открепите часть записей.");
        }
    }

    private IReadOnlyList<ClipboardEntry> PlanEvictionOrThrow(
        long newEntrySize,
        Guid? excludeEntryId = null,
        bool countExcludedAsPinned = false)
    {
        long pinnedBytes = _manifest.Entries
            .Where(e => e.Id != excludeEntryId && e.IsPinned)
            .Sum(e => e.PayloadSizeBytes);

        if (pinnedBytes > _maxStorageBytes)
        {
            throw new InvalidOperationException(
                "Закреплённые записи превышают установленный лимит хранилища. Увеличьте лимит в настройках или открепите часть записей.");
        }

        if (newEntrySize > _maxStorageBytes || pinnedBytes + newEntrySize > _maxStorageBytes)
        {
            string reason = countExcludedAsPinned
                ? "Обновлённая закреплённая запись не помещается в установленный лимит хранилища."
                : "Новая запись не помещается в установленный лимит хранилища с учётом закреплённых записей.";
            throw new InvalidOperationException(reason);
        }

        long currentUsed = _manifest.Entries
            .Where(e => e.Id != excludeEntryId)
            .Sum(e => e.PayloadSizeBytes);

        if (currentUsed + newEntrySize <= _maxStorageBytes)
        {
            return Array.Empty<ClipboardEntry>();
        }

        var evicted = new List<ClipboardEntry>();
        foreach (ClipboardEntry candidate in _manifest.Entries
            .Where(e => e.Id != excludeEntryId && !e.IsPinned)
            .OrderBy(e => e.CreatedAtUtc))
        {
            evicted.Add(candidate);
            currentUsed -= candidate.PayloadSizeBytes;
            if (currentUsed + newEntrySize <= _maxStorageBytes)
            {
                break;
            }
        }

        return evicted;
    }

    private void DeleteEvictedObjectFiles(IReadOnlyList<ClipboardEntry> evicted)
    {
        if (evicted.Count == 0)
        {
            return;
        }

        var files = new List<string>();
        foreach (ClipboardEntry entry in evicted)
        {
            if (entry.Type == ClipboardEntryType.FileGroup)
            {
                files.AddRange(entry.Files.Select(f => f.ObjectFileName));
            }
            else if (!string.IsNullOrWhiteSpace(entry.ObjectFileName))
            {
                files.Add(entry.ObjectFileName);
            }
        }

        _repository.DeleteObjectFiles(files);
    }

    private static string ComputeTextContentHash(byte[] vaultKey, string text)
    {
        byte[] hashKey = HKDF.DeriveKey(HashAlgorithmName.SHA256, vaultKey, 32, info: ContentHashHkdfInfo);
        byte[] textBytes = Encoding.UTF8.GetBytes(text);
        try
        {
            byte[] mac = HMACSHA256.HashData(hashKey, textBytes);
            return Convert.ToBase64String(mac);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(hashKey);
            CryptographicOperations.ZeroMemory(textBytes);
        }
    }

    private static string ComputeFileGroupContentHash(
        byte[] vaultKey,
        IReadOnlyList<(StoredFileItem Item, string ContentHmac)> staged)
    {
        byte[] hashKey = HKDF.DeriveKey(HashAlgorithmName.SHA256, vaultKey, 32, info: ContentHashHkdfInfo);
        try
        {
            using var hmac = new HMACSHA256(hashKey);
            foreach (var (item, fileHmac) in staged.OrderBy(s => s.Item.FileName, StringComparer.OrdinalIgnoreCase))
            {
                byte[] line = Encoding.UTF8.GetBytes($"{item.FileName}|{item.SizeBytes}|{fileHmac}\n");
                hmac.TransformBlock(line, 0, line.Length, null, 0);
            }

            hmac.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
            return Convert.ToBase64String(hmac.Hash ?? Array.Empty<byte>());
        }
        finally
        {
            CryptographicOperations.ZeroMemory(hashKey);
        }
    }

    private static string BuildFileGroupPreview(IReadOnlyList<StoredFileItem> items)
    {
        if (items.Count == 1)
        {
            return items[0].FileName;
        }

        string names = string.Join(", ", items.Take(3).Select(i => i.FileName));
        if (items.Count > 3)
        {
            names += $" и ещё {items.Count - 3}";
        }

        return $"Файлов: {items.Count} ({names})";
    }

    private static string BuildPreview(string text)
    {
        string normalized = text.Replace("\r\n", " ").Replace('\n', ' ').Replace('\r', ' ').Trim();
        if (normalized.Length <= MaxPreviewLength)
        {
            return normalized;
        }

        return normalized[..MaxPreviewLength] + "…";
    }

    public void Dispose()
    {
        _syncLock.Dispose();
    }
}
