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

        if (!File.Exists(action.Path))
        {
            return new ActionExecutionResult(false, $"Файл не найден: {action.Path}");
        }

        var workingDir = !string.IsNullOrWhiteSpace(action.WorkingDirectory)
            ? action.WorkingDirectory.Trim()
            : Path.GetDirectoryName(action.Path) ?? string.Empty;

        if (!string.IsNullOrWhiteSpace(workingDir) && !Directory.Exists(workingDir))
        {
            return new ActionExecutionResult(false, $"Рабочая директория не найдена: {workingDir}");
        }

        try
        {
            var startInfo = action.Kind == LaunchActionKind.Bat
                ? CreateBatStartInfo(action.Path, action.Arguments, workingDir, action.WindowStyle)
                : CreateExeStartInfo(action.Path, action.Arguments, workingDir, action.WindowStyle);

            using var process = Process.Start(startInfo);
            if (process is null)
            {
                return new ActionExecutionResult(false, $"Не удалось запустить: {action.Path}");
            }

            return new ActionExecutionResult(true, $"Запущено: {Path.GetFileName(action.Path)}", process.Id);
        }
        catch (Exception ex)
        {
            return new ActionExecutionResult(false, $"Ошибка запуска {Path.GetFileName(action.Path)}: {ex.Message}");
        }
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
