using System;
using System.IO;
using FastFolders.Core.Database;
using FastFolders.Core.Models;

namespace FastFolders.Core.Storage
{
    public class LibraryManager
    {
        public string RootPath { get; private set; }
        public DatabaseManager Database { get; private set; }
        public SafeStorageService Storage { get; private set; }

        public string ObjectsDir => Path.Combine(RootPath, "Objects");
        public string ShortcutsDir => Path.Combine(RootPath, "Shortcuts");
        public string CacheIconsDir => Path.Combine(RootPath, "Cache", "Icons");
        public string TempDir => Path.Combine(RootPath, "Temp");
        public string OperationsJournalDir => Path.Combine(RootPath, "Operations", "journal");
        public string LogsDir => Path.Combine(RootPath, "Logs");
        public string DatabasePath => Path.Combine(RootPath, "database.sqlite");

        public LibraryManager(string rootPath)
        {
            RootPath = rootPath;
            Database = new DatabaseManager(DatabasePath);
            Storage = new SafeStorageService(this);
        }

        public static bool CheckLibraryAvailability(string? libraryPath, out string errorMessage)
        {
            errorMessage = "";
            if (string.IsNullOrWhiteSpace(libraryPath))
            {
                errorMessage = "Путь к библиотеке не задан.";
                return false;
            }

            try
            {
                string? root = Path.GetPathRoot(libraryPath);
                if (!string.IsNullOrEmpty(root) && !Directory.Exists(root))
                {
                    errorMessage = $"Диск или том \"{root}\" недоступен или отключен.";
                    return false;
                }

                if (!Directory.Exists(libraryPath))
                {
                    errorMessage = $"Папка библиотеки не найдена: \"{libraryPath}\".";
                    return false;
                }

                // Check read/write permissions
                string testFile = Path.Combine(libraryPath, $".access_check_{Guid.NewGuid():N}");
                File.WriteAllText(testFile, "test");
                File.Delete(testFile);

                return true;
            }
            catch (Exception ex)
            {
                errorMessage = $"Ошибка доступа к библиотеке: {ex.Message}";
                return false;
            }
        }

        public void InitializeStructure()
        {
            Directory.CreateDirectory(RootPath);
            Directory.CreateDirectory(ObjectsDir);
            Directory.CreateDirectory(ShortcutsDir);
            Directory.CreateDirectory(CacheIconsDir);
            Directory.CreateDirectory(TempDir);
            Directory.CreateDirectory(OperationsJournalDir);
            Directory.CreateDirectory(LogsDir);

            // Initialize SQLite DB schema
            Database.InitializeSchema();

            // Perform crash recovery if any operations were interrupted
            Storage.RecoverPendingOperations();

            Log("Библиотека FastFolders успешно инициализирована.");
        }

        public string GetItemFullPath(ItemModel item)
        {
            if (item.Kind == ItemKind.Shortcut && !string.IsNullOrEmpty(item.ShortcutRelativePath))
            {
                return Path.Combine(RootPath, item.ShortcutRelativePath);
            }
            if (!string.IsNullOrEmpty(item.RelativeStoragePath))
            {
                return Path.Combine(RootPath, item.RelativeStoragePath);
            }
            return "";
        }

        public void CleanupEmptyStorageDirectories()
        {
            foreach (var baseDir in new[] { ObjectsDir, ShortcutsDir })
            {
                try
                {
                    if (!Directory.Exists(baseDir)) continue;
                    foreach (var subDir in Directory.GetDirectories(baseDir))
                    {
                        try
                        {
                            if (Directory.GetFileSystemEntries(subDir).Length == 0)
                            {
                                var attrs = File.GetAttributes(subDir);
                                if ((attrs & FileAttributes.ReadOnly) != 0)
                                {
                                    File.SetAttributes(subDir, attrs & ~FileAttributes.ReadOnly);
                                }
                                Directory.Delete(subDir, false);
                            }
                        }
                        catch { }
                    }
                }
                catch { }
            }
        }

        public void Log(string message)
        {
            try
            {
                if (!Directory.Exists(LogsDir)) Directory.CreateDirectory(LogsDir);
                string logFile = Path.Combine(LogsDir, "library.log");
                File.AppendAllText(logFile, $"[{DateTime.UtcNow:yyyy-MM-dd HH:mm:ss.fff}] {message}\r\n");
            }
            catch { }
        }
    }
}
