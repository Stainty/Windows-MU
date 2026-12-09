using System.Diagnostics;
using System.IO;
using DesktopPresets.App.Models;

namespace DesktopPresets.App.Services;

public sealed record ActionExecutionResult(bool Success, string Message, int? ProcessId = null);

/// <summary>
/// Безопасный запуск EXE и BAT с аргументами и рабочей директорией (без прав администратора).
/// </summary>
public sealed class ProcessLaunchService
{
    public ActionExecutionResult Launch(LaunchAction action)
    {
        if (string.IsNullOrWhiteSpace(action.Path))
        {
            return new ActionExecutionResult(false, "Не указан путь к файлу.");
        }

        var resolvedPath = ResolveExecutableOrFile(action.Path.Trim());
        if (resolvedPath is null)
        {
            return new ActionExecutionResult(false, $"Файл не найден: {action.Path}");
        }

        var workingDir = !string.IsNullOrWhiteSpace(action.WorkingDirectory)
            ? action.WorkingDirectory.Trim()
            : Path.GetDirectoryName(resolvedPath) ?? string.Empty;

        if (action.Kind == LaunchActionKind.Bat && workingDir.StartsWith(@"\\", StringComparison.Ordinal))
        {
            workingDir = Environment.SystemDirectory;
        }

        if (!string.IsNullOrWhiteSpace(workingDir) && !Directory.Exists(workingDir))
        {
            return new ActionExecutionResult(false, $"Рабочая директория не найдена: {workingDir}");
        }

        try
        {
            var startInfo = action.Kind == LaunchActionKind.Bat
                ? CreateBatStartInfo(resolvedPath, action.Arguments, workingDir, action.WindowStyle)
                : CreateExeStartInfo(resolvedPath, action.Arguments, workingDir, action.WindowStyle);

            using var process = Process.Start(startInfo);
            if (process is null)
            {
                return new ActionExecutionResult(false, $"Не удалось запустить: {resolvedPath}");
            }

            int? pid = null;
            try { pid = process.Id; } catch { }
            return new ActionExecutionResult(true, $"Запущено: {Path.GetFileName(resolvedPath)}", pid);
        }
        catch (Exception ex)
        {
            return new ActionExecutionResult(false, $"Ошибка запуска {Path.GetFileName(resolvedPath)}: {ex.Message}");
        }
    }

    private static string? ResolveExecutableOrFile(string path)
    {
        if (File.Exists(path))
        {
            return path;
        }

        // Если указано имя команды без пути (например, notepad.exe или wt.exe), ищем в PATH.
        if (!Path.IsPathRooted(path) && !path.Contains(Path.DirectorySeparatorChar) && !path.Contains(Path.AltDirectorySeparatorChar))
        {
            var envPath = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
            foreach (var dir in envPath.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                var candidate = Path.Combine(dir.Trim(), path);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
        }

        return null;
    }

    private static ProcessStartInfo CreateExeStartInfo(string exePath, string arguments, string workingDir, LaunchWindowStyle windowStyle)
    {
        return new ProcessStartInfo
        {
            FileName = exePath,
            Arguments = arguments ?? string.Empty,
            WorkingDirectory = workingDir,
            UseShellExecute = false,
            WindowStyle = ToProcessWindowStyle(windowStyle)
        };
    }

    private static ProcessStartInfo CreateBatStartInfo(string batPath, string arguments, string workingDir, LaunchWindowStyle windowStyle)
    {
        return new ProcessStartInfo
        {
            FileName = "cmd.exe",
            Arguments = BuildCmdArguments(batPath, arguments),
            WorkingDirectory = workingDir,
            UseShellExecute = false,
            WindowStyle = ToProcessWindowStyle(windowStyle)
        };
    }

    private static ProcessWindowStyle ToProcessWindowStyle(LaunchWindowStyle style) => style switch
    {
        LaunchWindowStyle.Minimized => ProcessWindowStyle.Minimized,
        LaunchWindowStyle.Maximized => ProcessWindowStyle.Maximized,
        _ => ProcessWindowStyle.Normal
    };

    /// <summary>
    /// Формирует аргументы для cmd.exe /d /s /c с внешней парой кавычек,
    /// чтобы пути с пробелами, кириллицей и спецсимволами не ломались.
    /// </summary>
    public static string BuildCmdArguments(string batPath, string? arguments)
    {
        var trimmedArgs = arguments?.Trim();
        var innerCommand = string.IsNullOrWhiteSpace(trimmedArgs)
            ? $"\"{batPath}\""
            : $"\"{batPath}\" {trimmedArgs}";

        return $"/d /s /c \"{innerCommand}\"";
    }
}
