using System.Diagnostics;
using System.IO;
using DesktopPresets.App.Models;
using DesktopPresets.App.Win32;

namespace DesktopPresets.App.Services;

/// <summary>
/// Асинхронная активация пресета: последовательность EXE/BAT/URL, задержки, ожидание окон и размещение.
/// </summary>
public sealed class ActivationCoordinator
{
    private static readonly TimeSpan DefaultWindowWaitTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(300);

    private readonly SemaphoreSlim _activationLock = new(1, 1);
    private readonly MonitorService _monitorService = new();
    private readonly WindowDiscovery _windowDiscovery = new();
    private readonly WindowIdentityMatcher _matcher = new();
    private readonly WindowPlacementService _placementService = new();
    private readonly ProcessLaunchService _processLaunchService = new();
    private readonly UrlLaunchService _urlLaunchService = new();

    public bool IsActivating => _activationLock.CurrentCount == 0;

    public async Task<ActivationReport> ActivateAsync(
        Preset preset,
        IProgress<string>? progress,
        CancellationToken cancellationToken)
    {
        if (!await _activationLock.WaitAsync(0, CancellationToken.None))
        {
            return new ActivationReport
            {
                PresetName = preset.Name,
                WasCancelled = false,
                ActionResults =
                [
                    new ActionStepResult(preset.Name, LaunchActionKind.Exe, ActionStepStatus.Failed, "Другая активация пресета уже выполняется.")
                ]
            };
        }

        try
        {
            return await ActivateInternalAsync(preset, progress, cancellationToken);
        }
        finally
        {
            _activationLock.Release();
        }
    }

    private async Task<ActivationReport> ActivateInternalAsync(
        Preset preset,
        IProgress<string>? progress,
        CancellationToken cancellationToken)
    {
        var launchActions = preset.LaunchActions.ToList();
        var windows = preset.Windows.ToList();
        var actionResults = new List<ActionStepResult>();
        var wasCancelled = false;

        LoggingService.Info($"Начата активация пресета '{preset.Name}' (действий: {launchActions.Count}, окон: {windows.Count}).");

        IReadOnlyList<MonitorInfoItem> monitors;
        IReadOnlyList<DiscoveredWindow> initialWindows;
        HashSet<string> runningProcessPaths;

        try
        {
            monitors = await Task.Run(() => _monitorService.GetMonitors(), cancellationToken);
            initialWindows = await Task.Run(() => _windowDiscovery.DiscoverUserWindows(resolveLaunchers: false), cancellationToken);
            runningProcessPaths = await Task.Run(GetRunningProcessPaths, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            return new ActivationReport
            {
                PresetName = preset.Name,
                WasCancelled = true
            };
        }

        var launchedExePaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var styleEnforcementTasks = new List<Task>();

        // 1. Последовательно выполняем LaunchActions.
        foreach (var action in launchActions)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                wasCancelled = true;
                actionResults.Add(new ActionStepResult(action.TitleDisplay, action.Kind, ActionStepStatus.Cancelled, "Отменено пользователем."));
                break;
            }

            progress?.Report($"Выполняется: {action.TitleDisplay} ({action.KindDisplay})…");

            try
            {
                if (action.Kind == LaunchActionKind.Exe)
                {
                    var alreadyRunning = action.LaunchIfMissing &&
                        !string.IsNullOrWhiteSpace(action.Path) &&
                        (launchedExePaths.Contains(action.Path) ||
                         IsApplicationAlreadyRunning(action.Path, action.Arguments, initialWindows, runningProcessPaths));

                    if (alreadyRunning)
                    {
                        actionResults.Add(new ActionStepResult(
                            action.TitleDisplay,
                            action.Kind,
                            ActionStepStatus.ReusedExisting,
                            "Приложение уже запущено — повторный запуск пропущен."));
                    }
                    else
                    {
                        var needsWindowStyleEnforcement = action.WindowStyle is LaunchWindowStyle.Minimized or LaunchWindowStyle.Maximized;
                        HashSet<IntPtr>? beforeHwnds = needsWindowStyleEnforcement
                            ? (await Task.Run(() => _windowDiscovery.DiscoverUserWindows(resolveLaunchers: false), cancellationToken))
                                .Select(w => w.Hwnd)
                                .ToHashSet()
                            : null;

                        var res = await Task.Run(() => _processLaunchService.Launch(action), cancellationToken);
                        if (res.Success && !string.IsNullOrWhiteSpace(action.Path))
                        {
                            launchedExePaths.Add(action.Path);
                        }

                        actionResults.Add(new ActionStepResult(
                            action.TitleDisplay,
                            action.Kind,
                            res.Success ? ActionStepStatus.Executed : ActionStepStatus.Failed,
                            res.Message));

                        if (res.Success && needsWindowStyleEnforcement && beforeHwnds is not null)
                        {
                            styleEnforcementTasks.Add(EnforceLaunchedWindowStyleAsync(action, res.ProcessId, beforeHwnds, cancellationToken));
                        }
                    }
                }
                else if (action.Kind == LaunchActionKind.Bat)
                {
                    var res = await Task.Run(() => _processLaunchService.Launch(action), cancellationToken);
                    actionResults.Add(new ActionStepResult(
                        action.TitleDisplay,
                        action.Kind,
                        res.Success ? ActionStepStatus.Executed : ActionStepStatus.Failed,
                        res.Message));
                }
                else if (action.Kind == LaunchActionKind.Url)
                {
                    var res = await Task.Run(() => _urlLaunchService.Launch(action), cancellationToken);
                    actionResults.Add(new ActionStepResult(
                        action.TitleDisplay,
                        action.Kind,
                        res.Success ? ActionStepStatus.Executed : ActionStepStatus.Failed,
                        res.Message));
                }
            }
            catch (OperationCanceledException)
            {
                wasCancelled = true;
                actionResults.Add(new ActionStepResult(action.TitleDisplay, action.Kind, ActionStepStatus.Cancelled, "Отменено пользователем."));
                break;
            }

            if (action.DelayAfterMs > 0)
            {
                try
                {
                    await Task.Delay(action.DelayAfterMs, cancellationToken);
                }
                catch (OperationCanceledException)
                {
                    wasCancelled = true;
                    break;
                }
            }
        }

        if (!wasCancelled && styleEnforcementTasks.Count > 0)
        {
            var pending = styleEnforcementTasks.Where(t => !t.IsCompleted).ToList();
            if (pending.Count > 0)
            {
                progress?.Report("Применение свёрнутого/развёрнутого состояния окон…");
                await Task.WhenAll(pending);
            }
        }

        // 2. Дозапуск отсутствующих EXE из списка окон (если для них не было отдельного LaunchAction).
        if (!wasCancelled)
        {
            foreach (var spec in windows)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    wasCancelled = true;
                    break;
                }

                if (!spec.AutoLaunchIfMissing || string.IsNullOrWhiteSpace(spec.ExecutablePath))
                {
                    continue;
                }

                if (!string.IsNullOrWhiteSpace(spec.LaunchActionId) &&
                    launchActions.Any(a => a.Id == spec.LaunchActionId))
                {
                    continue;
                }

                if (launchedExePaths.Contains(spec.ExecutablePath) ||
                    IsApplicationAlreadyRunning(spec.ExecutablePath, string.Empty, initialWindows, runningProcessPaths))
                {
                    continue;
                }

                progress?.Report($"Запуск отсутствующего приложения: {spec.DisplayName}…");
                var fallbackAction = new LaunchAction
                {
                    Kind = LaunchActionKind.Exe,
                    Name = spec.DisplayName,
                    Path = spec.ExecutablePath,
                    WorkingDirectory = Path.GetDirectoryName(spec.ExecutablePath) ?? string.Empty,
                    LaunchIfMissing = true
                };

                try
                {
                    var res = await Task.Run(() => _processLaunchService.Launch(fallbackAction), cancellationToken);
                    launchedExePaths.Add(spec.ExecutablePath);
                    actionResults.Add(new ActionStepResult(
                        spec.DisplayName,
                        LaunchActionKind.Exe,
                        res.Success ? ActionStepStatus.Executed : ActionStepStatus.Failed,
                        res.Message));
                }
                catch (OperationCanceledException)
                {
                    wasCancelled = true;
                    break;
                }
            }
        }

        // 3. Ограниченное ожидание появления целевых окон и размещение.
        var windowResults = new List<WindowRestoreItemResult>();
        if (!wasCancelled && windows.Count > 0)
        {
            progress?.Report("Ожидание появления окон…");
            IReadOnlyList<WindowMatchResult> finalMatches = [];
            var deadline = DateTime.UtcNow + DefaultWindowWaitTimeout;

            while (true)
            {
                var liveWindows = await Task.Run(() => _windowDiscovery.DiscoverUserWindows(resolveLaunchers: false), CancellationToken.None);
                var timedOut = DateTime.UtcNow >= deadline;
                finalMatches = _matcher.Match(windows, liveWindows, allowSplashFallback: timedOut);

                var allResolved = finalMatches.All(m => m.Status is WindowMatchStatus.Matched or WindowMatchStatus.AccessDenied);
                if (allResolved || timedOut || cancellationToken.IsCancellationRequested)
                {
                    if (cancellationToken.IsCancellationRequested)
                    {
                        wasCancelled = true;
                    }
                    break;
                }

                try
                {
                    await Task.Delay(PollInterval, cancellationToken);
                }
                catch (OperationCanceledException)
                {
                    wasCancelled = true;
                    break;
                }
            }

            if (!wasCancelled)
            {
                progress?.Report("Размещение окон…");
                monitors = await Task.Run(() => _monitorService.GetMonitors(), CancellationToken.None);
                var effectiveMatches = ApplyActionWindowStyleOverrides(finalMatches, launchActions);
                windowResults.AddRange(_placementService.ApplyMatches(effectiveMatches, monitors));
            }
        }

        progress?.Report(wasCancelled ? "Активация отменена." : "Готово.");
        LoggingService.Info($"Завершена активация пресета '{preset.Name}' (отмена={wasCancelled}, действий={actionResults.Count}, окон={windowResults.Count}).");

        return new ActivationReport
        {
            PresetName = preset.Name,
            WasCancelled = wasCancelled,
            ActionResults = actionResults,
            WindowResults = windowResults
        };
    }

    private static IReadOnlyList<WindowMatchResult> ApplyActionWindowStyleOverrides(
        IReadOnlyList<WindowMatchResult> matches,
        IReadOnlyList<LaunchAction> launchActions)
    {
        return matches.Select(match =>
        {
            var linked = !string.IsNullOrWhiteSpace(match.Spec.LaunchActionId)
                ? launchActions.FirstOrDefault(a => a.Id == match.Spec.LaunchActionId)
                : null;

            linked ??= launchActions.FirstOrDefault(a =>
                a.Kind == LaunchActionKind.Exe &&
                a.WindowStyle == LaunchWindowStyle.Minimized &&
                MatchesSpecToAction(match.Spec, a));

            if (linked?.WindowStyle == LaunchWindowStyle.Minimized &&
                match.Spec.ShowState != WindowShowState.Minimized)
            {
                var overridden = new WindowSpec
                {
                    Id = match.Spec.Id,
                    DisplayName = match.Spec.DisplayName,
                    LaunchActionId = match.Spec.LaunchActionId,
                    ExecutablePath = match.Spec.ExecutablePath,
                    ProcessName = match.Spec.ProcessName,
                    ClassName = match.Spec.ClassName,
                    TitleHint = match.Spec.TitleHint,
                    MonitorDeviceName = match.Spec.MonitorDeviceName,
                    WorkAreaRelativeBounds = match.Spec.WorkAreaRelativeBounds,
                    ShowState = WindowShowState.Minimized,
                    AutoLaunchIfMissing = match.Spec.AutoLaunchIfMissing,
                    FriendlyMonitorName = match.Spec.FriendlyMonitorName
                };
                return match with { Spec = overridden };
            }

            return match;
        }).ToList();
    }

    private static bool MatchesSpecToAction(WindowSpec spec, LaunchAction action)
    {
        if (!string.IsNullOrWhiteSpace(spec.ExecutablePath) &&
            !string.IsNullOrWhiteSpace(action.Path) &&
            string.Equals(spec.ExecutablePath, action.Path, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var processStartTarget = ExtractProcessStartTargetName(action.Arguments);
        if (!string.IsNullOrWhiteSpace(processStartTarget) &&
            string.Equals(spec.ProcessName, processStartTarget, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var actionDir = Path.GetDirectoryName(action.Path);
        return !string.IsNullOrWhiteSpace(actionDir) &&
               !IsSharedSystemFolder(actionDir) &&
               !string.IsNullOrWhiteSpace(spec.ExecutablePath) &&
               spec.ExecutablePath.StartsWith(actionDir + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    private async Task EnforceLaunchedWindowStyleAsync(
        LaunchAction action,
        int? launchedPid,
        HashSet<IntPtr> beforeHwnds,
        CancellationToken cancellationToken)
    {
        var targetShowState = action.WindowStyle == LaunchWindowStyle.Minimized
            ? WindowShowState.Minimized
            : WindowShowState.Maximized;
        var cmd = action.WindowStyle == LaunchWindowStyle.Minimized
            ? NativeMethods.SW_SHOWMINNOACTIVE
            : NativeMethods.SW_SHOWMAXIMIZED;

        var startUtc = DateTime.UtcNow;
        var noWindowDeadline = startUtc + TimeSpan.FromSeconds(8);
        var hardDeadline = startUtc + TimeSpan.FromSeconds(14);
        DateTime? quietDeadline = null;
        var trackedHwnds = new Dictionary<IntPtr, DateTime>();

        while (DateTime.UtcNow < hardDeadline)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                break;
            }

            if (quietDeadline.HasValue)
            {
                if (DateTime.UtcNow >= quietDeadline.Value)
                {
                    break;
                }
            }
            else if (DateTime.UtcNow >= noWindowDeadline)
            {
                break;
            }

            var liveWindows = await Task.Run(() => _windowDiscovery.DiscoverUserWindows(resolveLaunchers: false), CancellationToken.None);
            var now = DateTime.UtcNow;

            foreach (var win in liveWindows)
            {
                if (beforeHwnds.Contains(win.Hwnd) || win.IsAccessDenied)
                {
                    continue;
                }

                if (!MatchesLaunchedAction(win, action, launchedPid))
                {
                    continue;
                }

                if (!trackedHwnds.TryGetValue(win.Hwnd, out var firstSeenUtc))
                {
                    trackedHwnds[win.Hwnd] = now;
                    firstSeenUtc = now;
                    // Продлеваем ожидание на случай поздних окон (например, основное окно Steam и окна рекламы/новостей).
                    quietDeadline = now + TimeSpan.FromSeconds(3.5);
                }

                // В первые 3 секунды жизни окна повторно применяем стиль, если приложение само развернуло его после создания.
                if ((now - firstSeenUtc).TotalSeconds <= 3.0 && win.ShowState != targetShowState)
                {
                    NativeMethods.ShowWindow(win.Hwnd, cmd);
                }
            }

            try
            {
                await Task.Delay(200, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private static bool MatchesLaunchedAction(DiscoveredWindow win, LaunchAction action, int? launchedPid)
    {
        if (launchedPid.HasValue && win.ProcessId == launchedPid.Value)
        {
            return true;
        }

        if (!string.IsNullOrWhiteSpace(action.Path) &&
            string.Equals(win.ExecutablePath, action.Path, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var processStartTarget = ExtractProcessStartTargetName(action.Arguments);
        if (!string.IsNullOrWhiteSpace(processStartTarget) &&
            string.Equals(win.ProcessName, processStartTarget, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var actionDir = Path.GetDirectoryName(action.Path);
        if (!string.IsNullOrWhiteSpace(actionDir) &&
            !IsSharedSystemFolder(actionDir) &&
            !string.IsNullOrWhiteSpace(win.ExecutablePath) &&
            win.ExecutablePath.StartsWith(actionDir + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return false;
    }

    private static bool IsSharedSystemFolder(string dir)
    {
        var normalized = dir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var systemDir = Environment.SystemDirectory.TrimEnd(Path.DirectorySeparatorChar);
        var windowsDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows).TrimEnd(Path.DirectorySeparatorChar);
        var progFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles).TrimEnd(Path.DirectorySeparatorChar);
        var progFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86).TrimEnd(Path.DirectorySeparatorChar);

        return string.Equals(normalized, systemDir, StringComparison.OrdinalIgnoreCase) ||
               string.Equals(normalized, windowsDir, StringComparison.OrdinalIgnoreCase) ||
               string.Equals(normalized, progFiles, StringComparison.OrdinalIgnoreCase) ||
               string.Equals(normalized, progFilesX86, StringComparison.OrdinalIgnoreCase);
    }

    private static string? ExtractProcessStartTargetName(string? arguments)
    {
        if (string.IsNullOrWhiteSpace(arguments))
        {
            return null;
        }

        const string marker = "--processStart";
        var idx = arguments.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
        if (idx < 0)
        {
            return null;
        }

        var rest = arguments[(idx + marker.Length)..].TrimStart(' ', '=');
        if (string.IsNullOrWhiteSpace(rest))
        {
            return null;
        }

        string token;
        if (rest.StartsWith('"'))
        {
            var endQuote = rest.IndexOf('"', 1);
            token = endQuote > 1 ? rest[1..endQuote] : rest.Trim('"');
        }
        else
        {
            var endSpace = rest.IndexOf(' ');
            token = endSpace > 0 ? rest[..endSpace] : rest;
        }

        return Path.GetFileNameWithoutExtension(token);
    }

    private static bool IsApplicationAlreadyRunning(
        string exePath,
        string arguments,
        IReadOnlyList<DiscoveredWindow> initialWindows,
        HashSet<string> runningProcessPaths)
    {
        if (initialWindows.Any(w => string.Equals(w.ExecutablePath, exePath, StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        if (runningProcessPaths.Contains(exePath))
        {
            return true;
        }

        var processStartTarget = ExtractProcessStartTargetName(arguments);
        if (!string.IsNullOrWhiteSpace(processStartTarget) &&
            (initialWindows.Any(w => string.Equals(w.ProcessName, processStartTarget, StringComparison.OrdinalIgnoreCase)) ||
             runningProcessPaths.Any(p => string.Equals(Path.GetFileNameWithoutExtension(p), processStartTarget, StringComparison.OrdinalIgnoreCase))))
        {
            return true;
        }

        var fileName = Path.GetFileNameWithoutExtension(exePath);
        if (string.Equals(fileName, "steam", StringComparison.OrdinalIgnoreCase) &&
            runningProcessPaths.Any(p => string.Equals(Path.GetFileNameWithoutExtension(p), "steam", StringComparison.OrdinalIgnoreCase) ||
                                         string.Equals(Path.GetFileNameWithoutExtension(p), "steamwebhelper", StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        return false;
    }

    private static HashSet<string> GetRunningProcessPaths()
    {
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var proc in Process.GetProcesses())
        {
            try
            {
                var hProcess = NativeMethods.OpenProcess(NativeMethods.PROCESS_QUERY_LIMITED_INFORMATION, false, (uint)proc.Id);
                if (hProcess != IntPtr.Zero)
                {
                    try
                    {
                        var buffer = new char[1024];
                        var size = (uint)buffer.Length;
                        if (NativeMethods.QueryFullProcessImageNameW(hProcess, 0, buffer, ref size))
                        {
                            paths.Add(new string(buffer, 0, (int)size));
                        }
                    }
                    finally
                    {
                        NativeMethods.CloseHandle(hProcess);
                    }
                }
            }
            catch
            {
            }
            finally
            {
                proc.Dispose();
            }
        }

        return paths;
    }
}
