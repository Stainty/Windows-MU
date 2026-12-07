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
            try
            {
                return TryReadInternal(filePath, out descriptor, throwOnIoError: false);
            }
            catch
            {
                descriptor = null;
                return false;
            }
        }

        private static bool TryReadInternal(string filePath, out FolderDescriptor? descriptor, bool throwOnIoError)
        {
            descriptor = null;
            if (!File.Exists(filePath)) return false;

            try
            {
                var fileInfo = new FileInfo(filePath);
                if (fileInfo.Length == 0) return false;

                string json = File.ReadAllText(filePath);
                descriptor = JsonSerializer.Deserialize<FolderDescriptor>(json, JsonOptions);
                return descriptor != null
                    && !string.IsNullOrWhiteSpace(descriptor.FolderId)
                    && Guid.TryParse(descriptor.FolderId, out _);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                if (throwOnIoError) throw;
                return false;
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
            if (TryReadInternal(filePath, out var existing, throwOnIoError: true) && existing != null)
            {
                return existing;
            }

            if (File.Exists(filePath))
            {
                var info = new FileInfo(filePath);
                if (info.Length > 0)
                {
                    // Avoid overwriting a non-empty .ffolder if it is malformed or temporarily unreadable
                    try
                    {
                        using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                    }
                    catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                    {
                        throw;
                    }
                }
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
