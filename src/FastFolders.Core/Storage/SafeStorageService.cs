using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using FastFolders.Core.Models;

namespace FastFolders.Core.Storage
{
    public class ImportResult
    {
        public bool Success { get; set; }
        public string SourcePath { get; set; } = "";
        public ItemModel? CreatedItem { get; set; }
        public string? ErrorMessage { get; set; }
    }

    public class SafeStorageService
    {
        private readonly LibraryManager _library;

        [ComImport]
        [Guid("00021401-0000-0000-C000-000000000046")]
        private class ShellLink { }

        [ComImport]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        [Guid("000214F9-0000-0000-C000-000000000046")]
        private interface IShellLinkW
        {
            void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszFile, int cchMaxPath, out IntPtr pfd, uint fFlags);
            void GetIDList(out IntPtr ppidl);
            void SetIDList(IntPtr pidl);
            void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszName, int cchMaxName);
            void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string pszName);
            void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszDir, int cchMaxPath);
            void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string pszDir);
            void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszArgs, int cchMaxPath);
            void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string pszArgs);
            void GetHotkey(out short pwHotkey);
            void SetHotkey(short wHotkey);
            void GetShowCmd(out int piShowCmd);
            void SetShowCmd(int iShowCmd);
            void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszIconPath, int cchIconPath, out int piIcon);
            void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string pszIconPath, int iIcon);
            void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string pszPathRel, uint dwReserved);
            void Resolve(IntPtr hwnd, uint fFlags);
            void SetPath([MarshalAs(UnmanagedType.LPWStr)] string pszFile);
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern void SHChangeNotify(int wEventId, uint uFlags, string pszPath1, string? pszPath2);

        private const int SHCNE_DELETE = 0x00000002;
        private const int SHCNE_RMDIR = 0x00000010;
        private const int SHCNE_UPDATEDIR = 0x00001000;
        private const uint SHCNF_PATHW = 0x0005;

        private static void NotifyShellDeleted(string path, bool isDir = false)
        {
            try
            {
                if (string.IsNullOrEmpty(path)) return;
                int eventId = isDir ? SHCNE_RMDIR : SHCNE_DELETE;
                SHChangeNotify(eventId, SHCNF_PATHW, path, null);
                string? parent = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(parent))
                {
                    SHChangeNotify(SHCNE_UPDATEDIR, SHCNF_PATHW, parent, null);
                }
            }
            catch { }
        }

        private static bool SafeDeleteSourceFile(string path)
        {
            for (int i = 0; i < 5; i++)
            {
                try
                {
                    if (!File.Exists(path)) return true;
                    var attrs = File.GetAttributes(path);
                    if ((attrs & FileAttributes.ReadOnly) != 0)
                    {
                        File.SetAttributes(path, attrs & ~FileAttributes.ReadOnly);
                    }
                    File.Delete(path);
                    return true;
                }
                catch
                {
                    System.Threading.Thread.Sleep(50 * (i + 1));
                }
            }
            return !File.Exists(path);
        }

        public SafeStorageService(LibraryManager library)
        {
            _library = library;
        }

        public static bool IsExecutableFile(string path)
        {
            string ext = Path.GetExtension(path);
            return ext.Equals(".exe", StringComparison.OrdinalIgnoreCase) ||
                   ext.Equals(".bat", StringComparison.OrdinalIgnoreCase) ||
                   ext.Equals(".cmd", StringComparison.OrdinalIgnoreCase) ||
                   ext.Equals(".msi", StringComparison.OrdinalIgnoreCase);
        }

        public static void CreateShortcutFile(string targetPath, string lnkPath)
        {
            string dir = Path.GetDirectoryName(lnkPath)!;
            if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);

            var link = (IShellLinkW)new ShellLink();
            link.SetPath(targetPath);
            link.SetWorkingDirectory(Path.GetDirectoryName(targetPath) ?? "");
            ((System.Runtime.InteropServices.ComTypes.IPersistFile)link).Save(lnkPath, true);
        }

        public void RecoverPendingOperations()
        {
            try
            {
                var pending = _library.Database.GetPendingOperations();
                foreach (var op in pending)
                {
                    _library.Log($"[Recovery] Найдена незавершенная операция {op.Id} ({op.Type}): {op.SourcePath} -> {op.DestinationPath}");

                    // Clean up partially copied destination only if the original source still exists
                    if (!string.IsNullOrEmpty(op.DestinationPath))
                    {
                        bool sourceStillExists = !string.IsNullOrEmpty(op.SourcePath) &&
                            (File.Exists(op.SourcePath) || Directory.Exists(op.SourcePath));

                        if (Directory.Exists(op.DestinationPath) && !sourceStillExists && !string.IsNullOrEmpty(op.SourcePath))
                        {
                            // Source was already moved to DestinationPath (e.g. same-volume Directory.Move before crash).
                            // Restore it back to SourcePath instead of deleting user data!
                            try
                            {
                                string? srcParent = Path.GetDirectoryName(op.SourcePath);
                                if (!string.IsNullOrEmpty(srcParent) && Directory.Exists(srcParent))
                                {
                                    Directory.Move(op.DestinationPath, op.SourcePath);
                                    _library.Log($"[Recovery] Восстановлена папка '{op.DestinationPath}' -> '{op.SourcePath}'");
                                }
                                else
                                {
                                    _library.Log($"[Recovery] Исходный путь недоступен, сохраняем '{op.DestinationPath}' от удаления.");
                                }
                            }
                            catch (Exception restoreEx)
                            {
                                _library.Log($"[Recovery] Не удалось вернуть папку '{op.DestinationPath}': {restoreEx.Message}");
                            }
                        }
                        else if (sourceStillExists)
                        {
                            if (File.Exists(op.DestinationPath))
                            {
                                try { File.Delete(op.DestinationPath); } catch { }
                            }
                            else if (Directory.Exists(op.DestinationPath))
                            {
                                try { Directory.Delete(op.DestinationPath, true); } catch { }
                            }
                        }
                    }

                    if (!string.IsNullOrEmpty(op.TempPath) && File.Exists(op.TempPath))
                    {
                        try { File.Delete(op.TempPath); } catch { }
                    }

                    _library.Database.UpdateOperationStatus(op.Id, OperationStatus.RolledBack, "Восстановлено при запуске приложения");
                }

                // Clean Temp folder
                if (Directory.Exists(_library.TempDir))
                {
                    foreach (var file in Directory.GetFiles(_library.TempDir))
                    {
                        try { File.Delete(file); } catch { }
                    }
                }
            }
            catch (Exception ex)
            {
                _library.Log($"[Recovery] Ошибка восстановления операций: {ex.Message}");
            }
        }

        public List<ImportResult> ImportPaths(string folderId, IEnumerable<string> sourcePaths, Func<string, bool>? onPromptExecutable = null, bool keepOriginal = false)
        {
            var results = new List<ImportResult>();

            foreach (var path in sourcePaths)
            {
                results.Add(ImportSinglePath(folderId, path, onPromptExecutable, keepOriginal));
            }

            return results;
        }

        public ImportResult ImportSinglePath(string folderId, string sourcePath, Func<string, bool>? onPromptExecutable = null, bool keepOriginal = false)
        {
            sourcePath = sourcePath.Trim().Trim('"');

            if (!File.Exists(sourcePath) && !Directory.Exists(sourcePath))
            {
                return new ImportResult
                {
                    Success = false,
                    SourcePath = sourcePath,
                    ErrorMessage = "Файл или папка не существует"
                };
            }

            bool isLnk = sourcePath.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase);
            bool isDir = Directory.Exists(sourcePath);

            string itemGuid = Guid.NewGuid().ToString();
            string fileName = Path.GetFileName(sourcePath);
            if (string.IsNullOrEmpty(fileName))
            {
                fileName = new DirectoryInfo(sourcePath).Name;
            }

            string displayName = GetUniqueDisplayName(folderId, isLnk ? Path.GetFileNameWithoutExtension(fileName) : fileName);
            int nextOrder = _library.Database.GetMaxOrderIndex(folderId) + 1;

            if (isLnk)
            {
                return ImportShortcut(folderId, itemGuid, sourcePath, fileName, displayName, nextOrder, keepOriginal);
            }
            else if (isDir)
            {
                return ImportDirectory(folderId, itemGuid, sourcePath, fileName, displayName, nextOrder, keepOriginal);
            }
            else
            {
                // Check if executable and prompt or create shortcut
                if (IsExecutableFile(sourcePath))
                {
                    bool createShortcut = true;
                    if (onPromptExecutable != null)
                    {
                        createShortcut = onPromptExecutable(sourcePath);
                    }

                    if (createShortcut)
                    {
                        return ImportAsNewShortcut(folderId, itemGuid, sourcePath, fileName, displayName, nextOrder);
                    }
                }

                return ImportFile(folderId, itemGuid, sourcePath, fileName, displayName, nextOrder, keepOriginal);
            }
        }

        private ImportResult ImportAsNewShortcut(string folderId, string itemGuid, string targetPath, string fileName, string displayName, int orderIndex)
        {
            string lnkFileName = $"{Path.GetFileNameWithoutExtension(fileName)}.lnk";
            string relPath = Path.Combine("Shortcuts", itemGuid, lnkFileName);
            string destFullPath = Path.Combine(_library.RootPath, relPath);

            try
            {
                CreateShortcutFile(targetPath, destFullPath);

                var item = new ItemModel
                {
                    Id = itemGuid,
                    FolderId = folderId,
                    DisplayName = displayName,
                    Kind = ItemKind.Shortcut,
                    ShortcutRelativePath = relPath,
                    OrderIndex = orderIndex,
                    CreatedAt = DateTime.UtcNow
                };

                _library.Database.InsertItem(item);
                _library.Log($"[Import] Создан ярлык для исполняемого файла: '{displayName}' -> '{targetPath}'");

                return new ImportResult
                {
                    Success = true,
                    SourcePath = targetPath,
                    CreatedItem = item
                };
            }
            catch (Exception ex)
            {
                _library.Log($"[Import] Ошибка создания ярлыка для '{targetPath}': {ex.Message}");
                return new ImportResult
                {
                    Success = false,
                    SourcePath = targetPath,
                    ErrorMessage = ex.Message
                };
            }
        }

        private ImportResult ImportShortcut(string folderId, string itemGuid, string sourcePath, string fileName, string displayName, int orderIndex, bool keepOriginal)
        {
            var op = new OperationModel
            {
                Type = "ImportShortcut",
                SourcePath = sourcePath,
                Status = OperationStatus.InProgress
            };

            string relPath = Path.Combine("Shortcuts", itemGuid, fileName);
            string destFullPath = Path.Combine(_library.RootPath, relPath);
            op.DestinationPath = destFullPath;

            _library.Database.CreateOperation(op);

            try
            {
                string destDir = Path.GetDirectoryName(destFullPath)!;
                if (!Directory.Exists(destDir)) Directory.CreateDirectory(destDir);

                // Copy shortcut file ONLY (never touch shortcut target!)
                File.Copy(sourcePath, destFullPath, true);

                if (!File.Exists(destFullPath) || new FileInfo(destFullPath).Length != new FileInfo(sourcePath).Length)
                {
                    throw new IOException("Ошибка проверки целостности скопированного ярлыка");
                }

                var item = new ItemModel
                {
                    Id = itemGuid,
                    FolderId = folderId,
                    DisplayName = displayName,
                    Kind = ItemKind.Shortcut,
                    ShortcutRelativePath = relPath,
                    OrderIndex = orderIndex,
                    CreatedAt = DateTime.UtcNow
                };

                _library.Database.CompleteImportItem(item, op.Id);

                if (!keepOriginal)
                {
                    // Safe move: delete original .lnk file now that library record is committed
                    bool deleted = SafeDeleteSourceFile(sourcePath);
                    if (!deleted)
                    {
                        _library.Log($"[Import] Не удалось удалить исходный ярлык '{sourcePath}'");
                    }
                    NotifyShellDeleted(sourcePath, isDir: false);
                }

                _library.Log($"[Import] Ярлык успешно импортирован: '{displayName}' -> {relPath}");

                return new ImportResult
                {
                    Success = true,
                    SourcePath = sourcePath,
                    CreatedItem = item
                };
            }
            catch (Exception ex)
            {
                TryMarkOperationFailed(op.Id, ex.Message);
                if (File.Exists(destFullPath))
                {
                    try { File.Delete(destFullPath); } catch { }
                }
                _library.Log($"[Import] Ошибка импорта ярлыка '{sourcePath}': {ex.Message}");
                return new ImportResult
                {
                    Success = false,
                    SourcePath = sourcePath,
                    ErrorMessage = ex.Message
                };
            }
        }

        private ImportResult ImportFile(string folderId, string itemGuid, string sourcePath, string fileName, string displayName, int orderIndex, bool keepOriginal)
        {
            var op = new OperationModel
            {
                Type = "ImportFile",
                SourcePath = sourcePath,
                Status = OperationStatus.InProgress
            };

            string relPath = Path.Combine("Objects", itemGuid, fileName);
            string destFullPath = Path.Combine(_library.RootPath, relPath);
            op.DestinationPath = destFullPath;

            _library.Database.CreateOperation(op);

            try
            {
                string destDir = Path.GetDirectoryName(destFullPath)!;
                if (!Directory.Exists(destDir)) Directory.CreateDirectory(destDir);

                // Copy file safely
                File.Copy(sourcePath, destFullPath, true);

                long sourceLen = new FileInfo(sourcePath).Length;
                long destLen = new FileInfo(destFullPath).Length;

                if (!File.Exists(destFullPath) || destLen != sourceLen)
                {
                    throw new IOException($"Проверка размера не сошлась: источник={sourceLen}, копия={destLen}");
                }

                var item = new ItemModel
                {
                    Id = itemGuid,
                    FolderId = folderId,
                    DisplayName = displayName,
                    Kind = ItemKind.StoredFile,
                    RelativeStoragePath = relPath,
                    OrderIndex = orderIndex,
                    CreatedAt = DateTime.UtcNow
                };

                _library.Database.CompleteImportItem(item, op.Id);

                if (!keepOriginal)
                {
                    // Safe move: delete original file now that it is secured in the library and database
                    bool deleted = SafeDeleteSourceFile(sourcePath);
                    if (!deleted)
                    {
                        _library.Log($"[Import] Не удалось удалить оригинал '{sourcePath}'");
                    }
                    NotifyShellDeleted(sourcePath, isDir: false);
                }

                _library.Log($"[Import] Файл успешно импортирован: '{displayName}' -> {relPath}");

                return new ImportResult
                {
                    Success = true,
                    SourcePath = sourcePath,
                    CreatedItem = item
                };
            }
            catch (Exception ex)
            {
                TryMarkOperationFailed(op.Id, ex.Message);
                if (File.Exists(destFullPath))
                {
                    try { File.Delete(destFullPath); } catch { }
                }
                _library.Log($"[Import] Ошибка импорта файла '{sourcePath}': {ex.Message}");
                return new ImportResult
                {
                    Success = false,
                    SourcePath = sourcePath,
                    ErrorMessage = ex.Message
                };
            }
        }

        private ImportResult ImportDirectory(string folderId, string itemGuid, string sourcePath, string dirName, string displayName, int orderIndex, bool keepOriginal)
        {
            var op = new OperationModel
            {
                Type = "ImportDirectory",
                SourcePath = sourcePath,
                Status = OperationStatus.InProgress
            };

            string relPath = Path.Combine("Objects", itemGuid, dirName);
            string destFullPath = Path.Combine(_library.RootPath, relPath);
            op.DestinationPath = destFullPath;

            _library.Database.CreateOperation(op);

            bool movedDirectly = false;
            try
            {
                string destParent = Path.GetDirectoryName(destFullPath)!;
                if (!Directory.Exists(destParent)) Directory.CreateDirectory(destParent);

                string sourceRoot = Path.GetPathRoot(sourcePath) ?? "";
                string destRoot = Path.GetPathRoot(destFullPath) ?? "";

                // If moving on the same volume, perform atomic directory move
                if (!keepOriginal && string.Equals(sourceRoot, destRoot, StringComparison.OrdinalIgnoreCase))
                {
                    try
                    {
                        Directory.Move(sourcePath, destFullPath);
                        movedDirectly = true;
                        NotifyShellDeleted(sourcePath, isDir: true);
                    }
                    catch (Exception exMove)
                    {
                        _library.Log($"[Import] Directory.Move не удался ({exMove.Message}), переключаемся на безопасное копирование");
                    }
                }

                if (!movedDirectly)
                {
                    CopyDirectoryRecursive(sourcePath, destFullPath);
                }

                var item = new ItemModel
                {
                    Id = itemGuid,
                    FolderId = folderId,
                    DisplayName = displayName,
                    Kind = ItemKind.StoredDirectory,
                    RelativeStoragePath = relPath,
                    OrderIndex = orderIndex,
                    CreatedAt = DateTime.UtcNow
                };

                _library.Database.CompleteImportItem(item, op.Id);

                // If copied in move mode, clean up source directory safely with retries
                if (!keepOriginal && !movedDirectly && Directory.Exists(sourcePath))
                {
                    bool deleted = SafeDeleteSourceDirectory(sourcePath);
                    if (!deleted)
                    {
                        _library.Log($"[Import] Не удалось удалить исходную папку '{sourcePath}' после нескольких попыток");
                    }
                    NotifyShellDeleted(sourcePath, isDir: true);
                }

                _library.Log($"[Import] Папка успешно импортирована: '{displayName}' -> {relPath}");

                return new ImportResult
                {
                    Success = true,
                    SourcePath = sourcePath,
                    CreatedItem = item
                };
            }
            catch (Exception ex)
            {
                TryMarkOperationFailed(op.Id, ex.Message);
                if (Directory.Exists(destFullPath))
                {
                    if (movedDirectly)
                    {
                        try
                        {
                            if (!Directory.Exists(sourcePath))
                            {
                                Directory.Move(destFullPath, sourcePath);
                                _library.Log($"[Import] Откат перемещения папки: '{destFullPath}' -> '{sourcePath}'");
                            }
                        }
                        catch (Exception rollbackEx)
                        {
                            _library.Log($"[Import] КРИТИЧНО: не удалось вернуть '{destFullPath}' обратно, папка сохранена на диске: {rollbackEx.Message}");
                        }
                    }
                    else
                    {
                        try { Directory.Delete(destFullPath, true); } catch { }
                    }
                }
                _library.Log($"[Import] Ошибка импорта папки '{sourcePath}': {ex.Message}");
                return new ImportResult
                {
                    Success = false,
                    SourcePath = sourcePath,
                    ErrorMessage = ex.Message
                };
            }
        }

        private static void ClearReadOnlyAttributes(string dirPath)
        {
            var stack = new Stack<string>();
            stack.Push(dirPath);

            while (stack.Count > 0)
            {
                string current = stack.Pop();
                try
                {
                    var dirInfo = new DirectoryInfo(current);
                    if ((dirInfo.Attributes & FileAttributes.ReparsePoint) != 0)
                    {
                        continue;
                    }
                    if ((dirInfo.Attributes & FileAttributes.ReadOnly) != 0)
                    {
                        dirInfo.Attributes &= ~FileAttributes.ReadOnly;
                    }

                    foreach (string file in Directory.GetFiles(current))
                    {
                        try
                        {
                            var attrs = File.GetAttributes(file);
                            if ((attrs & FileAttributes.ReadOnly) != 0)
                            {
                                File.SetAttributes(file, attrs & ~FileAttributes.ReadOnly);
                            }
                        }
                        catch { }
                    }

                    foreach (string subDir in Directory.GetDirectories(current))
                    {
                        stack.Push(subDir);
                    }
                }
                catch { }
            }
        }

        private static bool SafeDeleteSourceDirectory(string path)
        {
            for (int i = 0; i < 5; i++)
            {
                try
                {
                    if (!Directory.Exists(path)) return true;
                    ClearReadOnlyAttributes(path);
                    Directory.Delete(path, true);
                    return true;
                }
                catch
                {
                    System.Threading.Thread.Sleep(80 * (i + 1));
                }
            }

            try
            {
                if (Directory.Exists(path))
                {
                    return RecycleBinHelper.SendToRecycleBin(path, out _);
                }
            }
            catch { }

            return !Directory.Exists(path);
        }

        private string GetUniqueDisplayName(string folderId, string baseName)
        {
            var existingItems = _library.Database.GetItemsByFolderId(folderId);
            var names = new HashSet<string>(existingItems.Select(i => i.DisplayName), StringComparer.OrdinalIgnoreCase);

            if (!names.Contains(baseName)) return baseName;

            string nameWithoutExt = Path.GetFileNameWithoutExtension(baseName);
            string ext = Path.GetExtension(baseName);

            int counter = 2;
            while (true)
            {
                string candidate = string.IsNullOrEmpty(ext)
                    ? $"{nameWithoutExt} ({counter})"
                    : $"{nameWithoutExt} ({counter}){ext}";

                if (!names.Contains(candidate))
                {
                    return candidate;
                }
                counter++;
            }
        }

        private static void CopyDirectoryRecursive(string sourceDir, string destinationDir)
        {
            Directory.CreateDirectory(destinationDir);

            foreach (string file in Directory.GetFiles(sourceDir))
            {
                string destFile = Path.Combine(destinationDir, Path.GetFileName(file));
                File.Copy(file, destFile, true);
            }

            foreach (string subDir in Directory.GetDirectories(sourceDir))
            {
                var info = new DirectoryInfo(subDir);
                if ((info.Attributes & FileAttributes.ReparsePoint) != 0)
                {
                    continue;
                }
                string destSubDir = Path.Combine(destinationDir, info.Name);
                CopyDirectoryRecursive(subDir, destSubDir);
            }
        }

        /// <summary>
        /// Safely deletes an item from FastFolders by moving its original file/shortcut
        /// to the Windows Recycle Bin, then removing the database record.
        /// If the Recycle Bin operation fails, the file and database record remain untouched.
        /// </summary>
        public bool DeleteItemSafely(ItemModel item, out string? errorMessage)
        {
            errorMessage = null;
            string targetPath = _library.GetItemFullPath(item);

            if (File.Exists(targetPath) || Directory.Exists(targetPath))
            {
                bool recycled = RecycleBinHelper.SendToRecycleBin(targetPath, out errorMessage);
                if (!recycled)
                {
                    _library.Log($"[Delete] Не удалось переместить '{targetPath}' в Корзину: {errorMessage}");
                    return false;
                }
            }

            // Clean up empty storage directory if applicable
            try
            {
                string? parentDir = Path.GetDirectoryName(targetPath);
                if (!string.IsNullOrEmpty(parentDir) && Directory.Exists(parentDir))
                {
                    if (Directory.GetFileSystemEntries(parentDir).Length == 0)
                    {
                        Directory.Delete(parentDir);
                    }
                }
            }
            catch { }

            _library.Database.DeleteItem(item.Id);
            _library.Log($"[Delete] Элемент '{item.DisplayName}' ({item.Id}) успешно перемещен в Корзину и удален из базы.");
            return true;
        }

        private void TryMarkOperationFailed(string opId, string errorMessage)
        {
            try
            {
                _library.Database.UpdateOperationStatus(opId, OperationStatus.Failed, errorMessage);
            }
            catch (Exception dbEx)
            {
                _library.Log($"[Import] Не удалось обновить статус операции {opId}: {dbEx.Message}");
            }
        }
    }
}
