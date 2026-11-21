using System;

namespace FastFolders.Core.Models
{
    public enum ItemKind
    {
        StoredFile,
        StoredDirectory,
        Shortcut
    }

    public class ItemModel
    {
        public string Id { get; set; } = Guid.NewGuid().ToString();
        public string? FolderId { get; set; }
        public string DisplayName { get; set; } = "";
        public ItemKind Kind { get; set; } = ItemKind.StoredFile;
        public string? RelativeStoragePath { get; set; }
        public string? ShortcutRelativePath { get; set; }
        public int OrderIndex { get; set; } = 0;
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        public bool IsMissing { get; set; } = false;
    }
}
