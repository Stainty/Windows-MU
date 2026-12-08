using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using FastFolders.Core.Database;
using FastFolders.Core.Models;
using FastFolders.Core.Storage;

namespace FastFolders.Core.Lifecycle
{
    public class DesktopWatcher : IDisposable
    {
        private readonly DatabaseManager _db;
        private readonly LibraryManager _library;
        private readonly string _desktopPath;
        private FileSystemWatcher? _watcher;
        private System.Threading.Timer? _periodicTimer;

        // Cache mapping from FilePath -> FolderId
        private readonly ConcurrentDictionary<string, string> _pathToId = new(StringComparer.OrdinalIgnoreCase);
        private readonly ConcurrentDictionary<string, string> _idToPath = new(StringComparer.OrdinalIgnoreCase);
        private readonly object _syncLock = new();

        public event Action<string, string>? FolderCreatedOrInitialized; // folderId, path
        public event Action<string, string>? FolderRenamed;              // folderId, newName
        public event Action<string>? FolderDeleted;                      // folderId
        public event Action<string, string, List<ItemModel>>? FolderDeletedWithItems; // folderId, folderName, items

        public DesktopWatcher(LibraryManager library)
        {
            _library = library;
            _db = library.Database;
            _desktopPath = Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
        }

        public void Start()
        {
            ScanAndSyncDesktop();

            try
            {
                if (Directory.Exists(_desktopPath))
                {
                    _watcher = new FileSystemWatcher(_desktopPath, "*.ffolder")
                    {
                        NotifyFilter = NotifyFilters.FileName | NotifyFilters.Size | NotifyFilters.LastWrite | NotifyFilters.CreationTime,
                        IncludeSubdirectories = false,
                        EnableRaisingEvents = true
                    };

                    _watcher.Created += OnFileCreated;
                    _watcher.Renamed += OnFileRenamed;
                    _watcher.Deleted += OnFileDeleted;
                    _watcher.Changed += OnFileChanged;
                }
            }
            catch (Exception ex)
            {
                _library.Log($"[DesktopWatcher] Не удалось запустить FileSystemWatcher: {ex.Message}");
            }

            // Periodic sync every 2.5 seconds as a rock-solid safety net
            _periodicTimer = new System.Threading.Timer(_ => ScanAndSyncDesktop(), null, 2500, 2500);
        }

        public void ScanAndSyncDesktop()
        {
            lock (_syncLock)
            {
                try
                {
                    if (!Directory.Exists(_desktopPath)) return;

                    var files = Directory.GetFiles(_desktopPath, "*.ffolder");
                    var currentDesktopFiles = new ConcurrentDictionary<string, byte>(StringComparer.OrdinalIgnoreCase);

                    foreach (var file in files)
                    {
                        currentDesktopFiles[file] = 1;
                        ProcessFile(file);
                    }

                    // Check for deleted files that are no longer on desktop
                    foreach (var kvp in _pathToId)
                    {
                        if (!currentDesktopFiles.ContainsKey(kvp.Key) && !File.Exists(kvp.Key))
                        {
                            HandleRemovedContainer(kvp.Key, kvp.Value);
                        }
                    }
                }
                catch (Exception ex)
                {
                    _library.Log($"[DesktopWatcher] Ошибка сканирования рабочего стола: {ex.Message}");
                }
            }
        }

        private void ProcessFile(string filePath)
        {
            try
            {
                if (!File.Exists(filePath)) return;

                // Retry logic if file is locked during creation
                for (int attempt = 0; attempt < 5; attempt++)
                {
                    try
                    {
                        var descriptor = FolderDescriptor.EnsureInitialized(filePath);
                        string folderName = Path.GetFileNameWithoutExtension(filePath);

                        if (_idToPath.TryGetValue(descriptor.FolderId, out var prevPath) &&
                            !string.Equals(prevPath, filePath, StringComparison.OrdinalIgnoreCase) &&
                            !File.Exists(prevPath))
                        {
                            _pathToId.TryRemove(prevPath, out _);
                        }

                        _pathToId[filePath] = descriptor.FolderId;
                        _idToPath[descriptor.FolderId] = filePath;

                        // Check if exists in DB
                        var existing = _db.GetFolderById(descriptor.FolderId);
                        if (existing == null)
                        {
                            var folder = new FolderModel
                            {
                                Id = descriptor.FolderId,
                                DisplayName = folderName,
                                Style = FolderStyle.Custom,
                                CreatedAt = DateTime.UtcNow
                            };
                            _db.UpsertFolder(folder);
                            _library.Log($"[DesktopWatcher] Инициализирован контейнер: \"{folderName}\" ({descriptor.FolderId})");
                            FolderCreatedOrInitialized?.Invoke(descriptor.FolderId, filePath);
                        }
                        else
                        {
                            if (existing.DisplayName != folderName)
                            {
                                _db.UpdateFolderDisplayName(descriptor.FolderId, folderName);
                                _library.Log($"[DesktopWatcher] Переименован контейнер: \"{folderName}\" ({descriptor.FolderId})");
                                FolderRenamed?.Invoke(descriptor.FolderId, folderName);
                            }
                        }
                        break;
                    }
                    catch (IOException)
                    {
                        Thread.Sleep(100);
                    }
                }
            }
            catch (Exception ex)
            {
                _library.Log($"[DesktopWatcher] Ошибка обработки файла '{filePath}': {ex.Message}");
            }
        }

        private void OnFileCreated(object sender, FileSystemEventArgs e)
        {
            Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(250);
                    lock (_syncLock)
                    {
                        ProcessFile(e.FullPath);
                    }
                }
                catch (Exception ex)
                {
                    _library.Log($"[DesktopWatcher] OnFileCreated ex: {ex.Message}");
                }
            });
        }

        private void OnFileChanged(object sender, FileSystemEventArgs e)
        {
            Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(150);
                    lock (_syncLock)
                    {
                        ProcessFile(e.FullPath);
                    }
                }
                catch (Exception ex)
                {
                    _library.Log($"[DesktopWatcher] OnFileChanged ex: {ex.Message}");
                }
            });
        }

        private void OnFileRenamed(object sender, RenamedEventArgs e)
        {
            Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(150);

                    lock (_syncLock)
                    {
                        string oldPath = e.OldFullPath;
                        string newPath = e.FullPath;
                        string newName = Path.GetFileNameWithoutExtension(newPath);

                        if (_pathToId.TryRemove(oldPath, out string? folderId) ||
                            (FolderDescriptor.TryRead(newPath, out var desc) && desc != null && (folderId = desc.FolderId) != null))
                        {
                            _pathToId[newPath] = folderId;
                            _idToPath[folderId] = newPath;

                            _db.UpdateFolderDisplayName(folderId, newName);
                            _library.Log($"[DesktopWatcher] Переименован контейнер: \"{newName}\" ({folderId})");
                            FolderRenamed?.Invoke(folderId, newName);
                        }
                        else
                        {
                            ProcessFile(newPath);
                        }
                    }
                }
                catch (Exception ex)
                {
                    _library.Log($"[DesktopWatcher] OnFileRenamed ex: {ex.Message}");
                }
            });
        }

        private void OnFileDeleted(object sender, FileSystemEventArgs e)
        {
            lock (_syncLock)
            {
                try
                {
                    string deletedPath = e.FullPath;
                    if (_pathToId.TryGetValue(deletedPath, out string? folderId))
                    {
                        HandleRemovedContainer(deletedPath, folderId);
                    }
                }
                catch (Exception ex)
                {
                    _library.Log($"[DesktopWatcher] OnFileDeleted ex: {ex.Message}");
                }
            }
        }

        private void HandleRemovedContainer(string deletedPath, string folderId)
        {
            if (File.Exists(deletedPath)) return;

            // Ensure this folderId was not simply renamed/moved to another .ffolder on the desktop
            if (_idToPath.TryGetValue(folderId, out string? activePath) &&
                !string.Equals(activePath, deletedPath, StringComparison.OrdinalIgnoreCase) &&
                File.Exists(activePath))
            {
                _pathToId.TryRemove(deletedPath, out _);
                return;
            }

            if (Directory.Exists(_desktopPath))
            {
                foreach (var file in Directory.GetFiles(_desktopPath, "*.ffolder"))
                {
                    if (!string.Equals(file, deletedPath, StringComparison.OrdinalIgnoreCase) &&
                        FolderDescriptor.TryRead(file, out var desc) &&
                        desc != null &&
                        string.Equals(desc.FolderId, folderId, StringComparison.OrdinalIgnoreCase))
                    {
                        _pathToId.TryRemove(deletedPath, out _);
                        _pathToId[file] = folderId;
                        _idToPath[folderId] = file;
                        return;
                    }
                }
            }

            // Ensure we only handle removal once even if FileSystemWatcher and ScanAndSyncDesktop race
            if (!_pathToId.TryRemove(deletedPath, out _)) return;
            _idToPath.TryRemove(folderId, out _);

            var folderRecord = _db.GetFolderById(folderId);
            string folderName = folderRecord?.DisplayName ?? Path.GetFileNameWithoutExtension(deletedPath);
            var items = _db.GetItemsByFolderId(folderId);

            _db.DeleteFolder(folderId);
            _library.CleanupEmptyStorageDirectories();

            _library.Log($"[DesktopWatcher] Контейнер удален с рабочего стола: '{deletedPath}' ({folderId}), элементов было: {items.Count}.");
            FolderDeleted?.Invoke(folderId);

            if (items.Count > 0)
            {
                FolderDeletedWithItems?.Invoke(folderId, folderName, items);
            }
        }

        public string? GetFolderIdByPath(string filePath)
        {
            if (_pathToId.TryGetValue(filePath, out var id)) return id;
            if (FolderDescriptor.TryRead(filePath, out var desc) && desc != null)
            {
                _pathToId[filePath] = desc.FolderId;
                _idToPath[desc.FolderId] = filePath;
                return desc.FolderId;
            }
            return null;
        }

        public string? GetPathByFolderId(string folderId)
        {
            _idToPath.TryGetValue(folderId, out var path);
            return path;
        }

        public void Dispose()
        {
            _periodicTimer?.Dispose();
            _periodicTimer = null;

            if (_watcher != null)
            {
                _watcher.EnableRaisingEvents = false;
                _watcher.Dispose();
                _watcher = null;
            }
        }
    }
}
