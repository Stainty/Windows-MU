using System.IO;
using System.Runtime.InteropServices;

namespace DesktopPresets.App.Services;

/// <summary>
/// Разрешение пути к .exe из ярлыка Windows (.lnk) без сторонних библиотек.
/// </summary>
public static class ShortcutResolver
{
    public static (bool Success, string ExePath, string? Error) ResolveExecutablePath(string selectedPath)
    {
        if (string.IsNullOrWhiteSpace(selectedPath) || !File.Exists(selectedPath))
        {
            return (false, string.Empty, "Выбранный файл не найден.");
        }

        var ext = Path.GetExtension(selectedPath);
        if (string.Equals(ext, ".exe", StringComparison.OrdinalIgnoreCase))
        {
            return (true, selectedPath, null);
        }

        if (!string.Equals(ext, ".lnk", StringComparison.OrdinalIgnoreCase))
        {
            return (false, string.Empty, "Поддерживаются только файлы .exe и ярлыки .lnk.");
        }

        object? shell = null;
        object? shortcut = null;
        try
        {
            var shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType is null)
            {
                return (false, string.Empty, "Не удалось инициализировать WScript.Shell для чтения ярлыка.");
            }

            shell = Activator.CreateInstance(shellType);
            if (shell is null)
            {
                return (false, string.Empty, "Не удалось создать объект WScript.Shell.");
            }

            dynamic dynShell = shell;
            shortcut = dynShell.CreateShortcut(selectedPath);
            string targetPath = shortcut is not null ? (string)((dynamic)shortcut).TargetPath : string.Empty;

            if (string.IsNullOrWhiteSpace(targetPath) || !File.Exists(targetPath))
            {
                return (false, string.Empty, "Ярлык не указывает на существующий файл.");
            }

            if (!string.Equals(Path.GetExtension(targetPath), ".exe", StringComparison.OrdinalIgnoreCase))
            {
                return (false, string.Empty, "Ярлык указывает не на исполняемый файл (.exe).");
            }

            return (true, targetPath, null);
        }
        catch (Exception ex)
        {
            return (false, string.Empty, $"Ошибка чтения ярлыка: {ex.Message}");
        }
        finally
        {
            if (shortcut is not null && Marshal.IsComObject(shortcut))
            {
                Marshal.ReleaseComObject(shortcut);
            }
            if (shell is not null && Marshal.IsComObject(shell))
            {
                Marshal.ReleaseComObject(shell);
            }
        }
    }
}
