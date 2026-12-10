using System.IO;
using System.Runtime.InteropServices;

namespace DesktopPresets.App.Services;

public sealed record ResolvedShortcut(
    string TargetPath,
    string Arguments,
    string WorkingDirectory,
    string ShortcutName);

/// <summary>
/// Разрешение пути, аргументов и рабочей директории из ярлыков Windows (.lnk) без сторонних библиотек.
/// </summary>
public static class ShortcutResolver
{
    private static readonly object CacheLock = new();
    private static IReadOnlyList<ResolvedShortcut> _cachedShortcuts = [];
    private static DateTime _cacheExpiresAtUtc = DateTime.MinValue;

    public static (bool Success, string ExePath, string? Error) ResolveExecutablePath(string selectedPath)
    {
        var (success, shortcut, error) = ResolveShortcut(selectedPath);
        return success && shortcut is not null
            ? (true, shortcut.TargetPath, null)
            : (false, string.Empty, error);
    }

    public static (bool Success, ResolvedShortcut? Shortcut, string? Error) ResolveShortcut(string selectedPath)
    {
        if (string.IsNullOrWhiteSpace(selectedPath) || !File.Exists(selectedPath))
        {
            return (false, null, "Выбранный файл не найден.");
        }

        var ext = Path.GetExtension(selectedPath);
        if (string.Equals(ext, ".exe", StringComparison.OrdinalIgnoreCase))
        {
            var dir = Path.GetDirectoryName(selectedPath) ?? string.Empty;
            var name = Path.GetFileNameWithoutExtension(selectedPath);
            return (true, new ResolvedShortcut(selectedPath, string.Empty, dir, name), null);
        }

        if (!string.Equals(ext, ".lnk", StringComparison.OrdinalIgnoreCase))
        {
            return (false, null, "Поддерживаются только файлы .exe и ярлыки .lnk.");
        }

        object? shell = null;
        try
        {
            var shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType is null)
            {
                return (false, null, "Не удалось инициализировать WScript.Shell для чтения ярлыка.");
            }

            shell = Activator.CreateInstance(shellType);
            if (shell is null)
            {
                return (false, null, "Не удалось создать объект WScript.Shell.");
            }

            var resolved = ReadShortcutWithShell(shell, selectedPath);
            if (resolved is null)
            {
                return (false, null, "Ярлык не указывает на существующий исполняемый файл (.exe).");
            }

            return (true, resolved, null);
        }
        catch (Exception ex)
        {
            return (false, null, $"Ошибка чтения ярлыка: {ex.Message}");
        }
        finally
        {
            if (shell is not null && Marshal.IsComObject(shell))
            {
                Marshal.ReleaseComObject(shell);
            }
        }
    }

    /// <summary>
    /// Возвращает ярлыки .lnk из меню «Пуск» и рабочего стола (с кратким кэшированием).
    /// </summary>
    public static IReadOnlyList<ResolvedShortcut> GetStartMenuAndDesktopShortcuts(bool forceRefresh = false)
    {
        lock (CacheLock)
        {
            if (!forceRefresh && DateTime.UtcNow < _cacheExpiresAtUtc && _cachedShortcuts.Count > 0)
            {
                return _cachedShortcuts;
            }
        }

        var directories = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.StartMenu), "Programs"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu), "Programs"),
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory)
        }
        .Where(d => !string.IsNullOrWhiteSpace(d) && Directory.Exists(d))
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .ToArray();

        var list = new List<ResolvedShortcut>();
        object? shell = null;
        try
        {
            var shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType is null)
            {
                return list;
            }

            shell = Activator.CreateInstance(shellType);
            if (shell is null)
            {
                return list;
            }

            foreach (var root in directories)
            {
                IEnumerable<string> lnkFiles;
                try
                {
                    lnkFiles = Directory.EnumerateFiles(root, "*.lnk", SearchOption.AllDirectories);
                }
                catch
                {
                    continue;
                }

                foreach (var lnkPath in lnkFiles)
                {
                    var item = ReadShortcutWithShell(shell, lnkPath);
                    if (item is not null)
                    {
                        list.Add(item);
                    }
                }
            }
        }
        catch
        {
        }
        finally
        {
            if (shell is not null && Marshal.IsComObject(shell))
            {
                Marshal.ReleaseComObject(shell);
            }
        }

        lock (CacheLock)
        {
            _cachedShortcuts = list;
            _cacheExpiresAtUtc = DateTime.UtcNow.AddSeconds(15);
        }

        return list;
    }

    private static ResolvedShortcut? ReadShortcutWithShell(object shell, string lnkPath)
    {
        object? shortcut = null;
        try
        {
            dynamic dynShell = shell;
            shortcut = dynShell.CreateShortcut(lnkPath);
            if (shortcut is null)
            {
                return null;
            }

            dynamic dynShortcut = shortcut;
            string targetPath = dynShortcut.TargetPath ?? string.Empty;
            if (string.IsNullOrWhiteSpace(targetPath))
            {
                return null;
            }

            targetPath = Environment.ExpandEnvironmentVariables(targetPath.Trim());
            if (!File.Exists(targetPath) ||
                !string.Equals(Path.GetExtension(targetPath), ".exe", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            string args = dynShortcut.Arguments ?? string.Empty;
            string workDir = dynShortcut.WorkingDirectory ?? string.Empty;
            workDir = string.IsNullOrWhiteSpace(workDir)
                ? Path.GetDirectoryName(targetPath) ?? string.Empty
                : Environment.ExpandEnvironmentVariables(workDir.Trim());

            var name = Path.GetFileNameWithoutExtension(lnkPath);
            return new ResolvedShortcut(targetPath, args.Trim(), workDir, name);
        }
        catch
        {
            return null;
        }
        finally
        {
            if (shortcut is not null && Marshal.IsComObject(shortcut))
            {
                Marshal.ReleaseComObject(shortcut);
            }
        }
    }
}
