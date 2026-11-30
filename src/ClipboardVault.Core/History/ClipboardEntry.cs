namespace ClipboardVault.Core.History;

/// <summary>
/// Метаданные записи истории (хранятся внутри зашифрованного манифеста).
/// </summary>
public sealed class ClipboardEntry
{
    public Guid Id { get; set; }

    public ClipboardEntryType Type { get; set; }

    public DateTimeOffset CreatedAtUtc { get; set; }

    public long PayloadSizeBytes { get; set; }

    public bool IsPinned { get; set; }

    public string PreviewText { get; set; } = string.Empty;

    public string ObjectFileName { get; set; } = string.Empty;

    public string ContentHash { get; set; } = string.Empty;

    public List<StoredFileItem> Files { get; set; } = new();
}
