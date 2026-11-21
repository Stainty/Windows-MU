using System;

namespace FastFolders.Core.Models
{
    public enum FolderStyle
    {
        Windows,
        Custom
    }

    public class FolderModel
    {
        public string Id { get; set; } = Guid.NewGuid().ToString();
        public string DisplayName { get; set; } = "";
        public FolderStyle Style { get; set; } = FolderStyle.Windows;
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    }
}
