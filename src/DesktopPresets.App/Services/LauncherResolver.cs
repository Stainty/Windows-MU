using System.IO;

namespace DesktopPresets.App.Services;

public sealed record ResolvedLaunchInfo(
    string LaunchPath,
    bool AutoLaunchByDefault,
    string Note,
    string Arguments = "",
    string WorkingDirectory = "",
    string DisplayName = "");

/// <summary>
/// Автоматическое определение реального файла и параметров запуска:
/// дочерние процессы (steamwebhelper -> steam.exe), Squirrel/Electron (app-*/Exe -> Update.exe --processStart) и ярлыки меню «Пуск».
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

    private static readonly HashSet<string> BrowserProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "chrome",
        "msedge",
        "firefox",
        "opera",
        "browser",
        "brave",
        "vivaldi",
        "zen",
        "waterfox",
        "chromium"
    };

    public static bool IsBrowserProcess(string? processName) =>
        !string.IsNullOrWhiteSpace(processName) && BrowserProcesses.Contains(processName);

    public static ResolvedLaunchInfo Resolve(
        string executablePath,
        string processName,
        IReadOnlyList<ResolvedShortcut>? shortcuts = null)
    {
        if (string.IsNullOrWhiteSpace(executablePath))
        {
            return new ResolvedLaunchInfo(string.Empty, false, "Путь к EXE недоступен");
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

        var availableShortcuts = shortcuts ?? [];

        // 1. Squirrel / Velopack / Electron: ...\AppName\app-1.0.9045\AppName.exe -> ..\Update.exe --processStart AppName.exe
        var squirrelResolved = TryResolveSquirrelApp(executablePath, availableShortcuts);
        if (squirrelResolved is not null)
        {
            return squirrelResolved;
        }

        // 2. Steam: окно рисует steamwebhelper.exe, но запускать нужно steam.exe.
        if (string.Equals(processName, "steamwebhelper", StringComparison.OrdinalIgnoreCase))
        {
            var steamExe = FindFileInParentDirectories(executablePath, "steam.exe", maxLevels: 5);
            if (!string.IsNullOrWhiteSpace(steamExe))
            {
                var steamShortcut = FindShortcutByTarget(availableShortcuts, steamExe);
                return steamShortcut is not null
                    ? new ResolvedLaunchInfo(
                        steamShortcut.TargetPath,
                        true,
                        $"Авто: {steamShortcut.ShortcutName}",
                        steamShortcut.Arguments,
                        steamShortcut.WorkingDirectory,
                        steamShortcut.ShortcutName)
                    : new ResolvedLaunchInfo(steamExe, true, "Авто: steam.exe", DisplayName: "Steam");
            }

            return new ResolvedLaunchInfo(executablePath, false, "Дочерний процесс Steam — укажите steam.exe");
        }

        var isBrowser = IsBrowserProcess(processName);
        var defaultNote = isBrowser
            ? "откроется пустой браузер; нужные URL добавьте отдельно"
            : string.Empty;

        // 3. Универсальный поиск ярлыка меню «Пуск» / рабочего стола для найденного EXE (сохраняет аргументы и имя).
        var matchedShortcut = FindShortcutByTarget(availableShortcuts, executablePath);
        if (matchedShortcut is not null && !string.IsNullOrWhiteSpace(matchedShortcut.Arguments))
        {
            return new ResolvedLaunchInfo(
                matchedShortcut.TargetPath,
                true,
                isBrowser ? defaultNote : $"Ярлык: {matchedShortcut.ShortcutName}",
                matchedShortcut.Arguments,
                matchedShortcut.WorkingDirectory,
                matchedShortcut.ShortcutName);
        }

        return new ResolvedLaunchInfo(
            executablePath,
            true,
            defaultNote,
            WorkingDirectory: Path.GetDirectoryName(executablePath) ?? string.Empty,
            DisplayName: matchedShortcut?.ShortcutName ?? Path.GetFileNameWithoutExtension(executablePath));
    }

    private static ResolvedLaunchInfo? TryResolveSquirrelApp(
        string executablePath,
        IReadOnlyList<ResolvedShortcut> shortcuts)
    {
        var exeDir = Path.GetDirectoryName(executablePath);
        if (string.IsNullOrWhiteSpace(exeDir))
        {
            return null;
        }

        var folderName = Path.GetFileName(exeDir);
        var parentDir = Directory.GetParent(exeDir)?.FullName;
        if (string.IsNullOrWhiteSpace(parentDir))
        {
            return null;
        }

        var updateExe = Path.Combine(parentDir, "Update.exe");
        var looksVersioned = folderName.StartsWith("app-", StringComparison.OrdinalIgnoreCase) ||
                             folderName.StartsWith("version-", StringComparison.OrdinalIgnoreCase);

        if (!File.Exists(updateExe) && !looksVersioned)
        {
            return null;
        }

        if (!File.Exists(updateExe))
        {
            // Попробуем на уровень выше на случай вложенной структуры.
            var grandParent = Directory.GetParent(parentDir)?.FullName;
            if (!string.IsNullOrWhiteSpace(grandParent))
            {
                var candidate = Path.Combine(grandParent, "Update.exe");
                if (File.Exists(candidate))
                {
                    updateExe = candidate;
                }
            }
        }

        if (!File.Exists(updateExe))
        {
            return null;
        }

        var exeFileName = Path.GetFileName(executablePath);
        var appBaseName = Path.GetFileNameWithoutExtension(executablePath);

        // Ищем ярлык, указывающий на этот Update.exe и запускающий данное приложение.
        var matchingShortcut = shortcuts.FirstOrDefault(s =>
            string.Equals(s.TargetPath, updateExe, StringComparison.OrdinalIgnoreCase) &&
            (s.Arguments.Contains(exeFileName, StringComparison.OrdinalIgnoreCase) ||
             string.Equals(s.ShortcutName, appBaseName, StringComparison.OrdinalIgnoreCase)));

        if (matchingShortcut is not null)
        {
            return new ResolvedLaunchInfo(
                matchingShortcut.TargetPath,
                true,
                $"Ярлык: {matchingShortcut.ShortcutName}",
                matchingShortcut.Arguments,
                matchingShortcut.WorkingDirectory,
                matchingShortcut.ShortcutName);
        }

        return new ResolvedLaunchInfo(
            updateExe,
            true,
            "Авто: Update.exe",
            $"--processStart {exeFileName}",
            Path.GetDirectoryName(updateExe) ?? string.Empty,
            appBaseName);
    }

    private static ResolvedShortcut? FindShortcutByTarget(
        IReadOnlyList<ResolvedShortcut> shortcuts,
        string targetPath)
    {
        return shortcuts
            .Where(s => string.Equals(s.TargetPath, targetPath, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(s => !string.IsNullOrWhiteSpace(s.Arguments))
            .FirstOrDefault();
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
