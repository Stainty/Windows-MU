namespace ClipboardVault.Core.History;

/// <summary>
/// Зашифрованный индекс всех записей хранилища.
/// </summary>
public sealed class VaultManifest
{
    public int Version { get; set; } = 1;

    public List<ClipboardEntry> Entries { get; set; } = new();
}
