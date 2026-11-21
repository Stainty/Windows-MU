using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace FastFolders.Core.Lifecycle
{
    public class FolderDescriptor
    {
        [JsonPropertyName("schemaVersion")]
        public int SchemaVersion { get; set; } = 1;

        [JsonPropertyName("folderId")]
        public string FolderId { get; set; } = Guid.NewGuid().ToString();

        private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
        {
            WriteIndented = true
        };

        public static bool TryRead(string filePath, out FolderDescriptor? descriptor)
        {
            descriptor = null;
            if (!File.Exists(filePath)) return false;

            try
            {
                var fileInfo = new FileInfo(filePath);
                if (fileInfo.Length == 0) return false;

                string json = File.ReadAllText(filePath);
                descriptor = JsonSerializer.Deserialize<FolderDescriptor>(json, JsonOptions);
                return descriptor != null && !string.IsNullOrWhiteSpace(descriptor.FolderId);
            }
            catch
            {
                return false;
            }
        }

        public static void Write(string filePath, FolderDescriptor descriptor)
        {
            string json = JsonSerializer.Serialize(descriptor, JsonOptions);
            File.WriteAllText(filePath, json);
        }

        public static FolderDescriptor EnsureInitialized(string filePath)
        {
            if (TryRead(filePath, out var existing) && existing != null)
            {
                return existing;
            }

            var created = new FolderDescriptor
            {
                SchemaVersion = 1,
                FolderId = Guid.NewGuid().ToString()
            };

            Write(filePath, created);
            return created;
        }
    }
}
