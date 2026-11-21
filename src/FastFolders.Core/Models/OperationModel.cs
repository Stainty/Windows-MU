using System;

namespace FastFolders.Core.Models
{
    public enum OperationStatus
    {
        Pending,
        InProgress,
        Completed,
        Failed,
        RolledBack
    }

    public class OperationModel
    {
        public string Id { get; set; } = Guid.NewGuid().ToString();
        public string Type { get; set; } = "";
        public string? SourcePath { get; set; }
        public string? TempPath { get; set; }
        public string? DestinationPath { get; set; }
        public OperationStatus Status { get; set; } = OperationStatus.Pending;
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        public string? ErrorMessage { get; set; }
    }
}
