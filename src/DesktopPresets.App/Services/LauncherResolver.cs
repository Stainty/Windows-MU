using System.IO;

namespace DesktopPresets.App.Services;

public sealed record ResolvedLaunchInfo(string LaunchPath, bool AutoLaunchByDefault, string Note);

/// <summary>
/// Автоматическое определение реального файла запуска для дочерних/консольных процессов (например, steamwebhelper -> steam.exe).
/// </summary>
public static class LauncherResolver
{
    private static readonly HashSet<string> ConsoleOrWrapperProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "cmd",
        "winws",
        "conhost",
        "powershell",
        "pwsh"
    };

    public static ResolvedLaunchInfo Resolve(string executablePath, string processName)
    {
        if (string.IsNullOrWhiteSpace(executablePath))
        {
            return new ResolvedLaunchInfo(string.Empty, false, "Путь к EXE недоступен");
        }

        // Steam: окно рисует steamwebhelper.exe, но запускать нужно steam.exe.
        if (string.Equals(processName, "steamwebhelper", StringComparison.OrdinalIgnoreCase))
        {
            var steamExe = FindFileInParentDirectories(executablePath, "steam.exe", maxLevels: 5);
            if (!string.IsNullOrWhiteSpace(steamExe))
            {
                return new ResolvedLaunchInfo(steamExe, true, "Авто: steam.exe");
            }

            return new ResolvedLaunchInfo(executablePath, false, "Дочерний процесс Steam — укажите steam.exe");
        }

        // UWP-приложения хостятся внутри ApplicationFrameHost.exe.
        if (string.Equals(processName, "ApplicationFrameHost", StringComparison.OrdinalIgnoreCase))
        {
            return new ResolvedLaunchInfo(
                executablePath,
                false,
                "UWP-приложение — автозапуск отключён");
        }

        // Консольные процессы (cmd, winws и др.) обычно запускаются через .bat со своими аргументами.
        if (ConsoleOrWrapperProcesses.Contains(processName))
        {
            return new ResolvedLaunchInfo(
                executablePath,
                false,
                "Консоль/скрипт — при необходимости укажите .bat вручную");
        }

        return new ResolvedLaunchInfo(executablePath, true, string.Empty);
    }

    private static string? FindFileInParentDirectories(string startFilePath, string targetFileName, int maxLevels)
    {
        var dir = Path.GetDirectoryName(startFilePath);
        for (var i = 0; i < maxLevels && !string.IsNullOrWhiteSpace(dir); i++)
        {
            var candidate = Path.Combine(dir, targetFileName);
            if (File.Exists(candidate))
            {
                return candidate;
            }

            dir = Directory.GetParent(dir)?.FullName;
        }

        return null;
    }
}
