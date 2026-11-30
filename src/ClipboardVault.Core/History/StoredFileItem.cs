namespace ClipboardVault.Core.History;

/// <summary>
/// Метаданные отдельного файла внутри записи-группы.
/// </summary>
public sealed class StoredFileItem
{
    public Guid ObjectId { get; set; }

    public string FileName { get; set; } = string.Empty;

    public long SizeBytes { get; set; }

    public string ObjectFileName { get; set; } = string.Empty;
}
