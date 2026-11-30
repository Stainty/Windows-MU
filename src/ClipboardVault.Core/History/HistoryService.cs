using System.Security.Cryptography;
using System.Text;
using ClipboardVault.Core.Vault;

namespace ClipboardVault.Core.History;

/// <summary>
/// Бизнес-логика истории буфера обмена (создание, загрузка и чтение записей).
/// </summary>
public sealed class HistoryService
{
    private const int MaxPreviewLength = 140;

    private readonly IVaultKeyManager _keyManager;
    private readonly IVaultRepository _repository;
    private VaultManifest _manifest = new();
    private bool _isLoaded;

    public HistoryService(IVaultKeyManager keyManager, IVaultRepository repository)
    {
        _keyManager = keyManager;
        _repository = repository;
    }

    public IReadOnlyList<ClipboardEntry> Entries =>
        _manifest.Entries
            .OrderByDescending(e => e.CreatedAtUtc)
            .ToList();

    public void Load()
    {
        byte[] vaultKey = _keyManager.GetVaultKeyCopy();
        try
        {
            _repository.CleanupOrphanTempFiles();
            _manifest = _repository.LoadManifest(vaultKey);
            _isLoaded = true;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(vaultKey);
        }
    }

    public void ClearInMemory()
    {
        _manifest = new VaultManifest();
        _isLoaded = false;
    }

    public ClipboardEntry SaveText(string text)
    {
        EnsureLoaded();

        byte[] vaultKey = _keyManager.GetVaultKeyCopy();
        try
        {
            Guid id = Guid.NewGuid();
            long utf8Size = Encoding.UTF8.GetByteCount(text);

            var entry = new ClipboardEntry
            {
                Id = id,
                Type = ClipboardEntryType.Text,
                CreatedAtUtc = DateTimeOffset.UtcNow,
                PayloadSizeBytes = utf8Size,
                IsPinned = false,
                PreviewText = BuildPreview(text),
                ObjectFileName = $"{id:N}.enc"
            };

            var updatedManifest = new VaultManifest
            {
                Version = _manifest.Version,
                Entries = new List<ClipboardEntry>(_manifest.Entries) { entry }
            };

            _repository.SaveTextEntry(vaultKey, updatedManifest, entry, text);
            _manifest = updatedManifest;
            return entry;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(vaultKey);
        }
    }

    public ClipboardEntry? GetLatestEntry()
    {
        EnsureLoaded();
        return _manifest.Entries
            .OrderByDescending(e => e.CreatedAtUtc)
            .FirstOrDefault();
    }

    public string LoadTextContent(ClipboardEntry entry)
    {
        EnsureLoaded();

        byte[] vaultKey = _keyManager.GetVaultKeyCopy();
        try
        {
            return _repository.LoadTextContent(vaultKey, entry);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(vaultKey);
        }
    }

    private void EnsureLoaded()
    {
        if (!_isLoaded)
        {
            Load();
        }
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
}
