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

    private readonly MonitorService _monitorService = new();
    private readonly WindowDiscovery _windowDiscovery = new();
    private readonly WindowIdentityMatcher _matcher = new();
    private readonly WindowPlacementService _placementService = new();
    private readonly ProcessLaunchService _processLaunchService = new();
    private readonly UrlLaunchService _urlLaunchService = new();

    public async Task<ActivationReport> ActivateAsync(
        Preset preset,
        IProgress<string>? progress,
        CancellationToken cancellationToken)
    {
        var actionResults = new List<ActionStepResult>();
        var wasCancelled = false;

        LoggingService.Info($"Начата активация пресета '{preset.Name}' (действий: {preset.LaunchActions.Count}, окон: {preset.Windows.Count}).");

        var monitors = await Task.Run(() => _monitorService.GetMonitors(), cancellationToken);
        var initialWindows = await Task.Run(() => _windowDiscovery.DiscoverUserWindows(), cancellationToken);
        var launchedExePaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // 1. Последовательно выполняем LaunchActions.
        foreach (var action in preset.LaunchActions)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                wasCancelled = true;
                actionResults.Add(new ActionStepResult(action.TitleDisplay, action.Kind, ActionStepStatus.Cancelled, "Отменено пользователем."));
                break;
            }

            progress?.Report($"Выполняется: {action.TitleDisplay} ({action.KindDisplay})…");

            if (action.Kind == LaunchActionKind.Exe)
            {
                var alreadyRunning = action.LaunchIfMissing &&
                    !string.IsNullOrWhiteSpace(action.Path) &&
                    initialWindows.Any(w => string.Equals(w.ExecutablePath, action.Path, StringComparison.OrdinalIgnoreCase));

                if (alreadyRunning)
                {
                    actionResults.Add(new ActionStepResult(
                        action.TitleDisplay,
                        action.Kind,
                        ActionStepStatus.ReusedExisting,
                        "Приложение уже открыто — повторный запуск пропущен."));
                }
                else
                {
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

        // 2. Дозапуск отсутствующих EXE из списка окон (если для них не было отдельного LaunchAction).
        if (!wasCancelled)
        {
            foreach (var spec in preset.Windows)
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

                // Если окно уже привязано к действию из LaunchActions (например, steam.exe или .bat), не запускаем его повторно по ExecutablePath окна.
                if (!string.IsNullOrWhiteSpace(spec.LaunchActionId) &&
                    preset.LaunchActions.Any(a => a.Id == spec.LaunchActionId))
                {
                    continue;
                }

                if (launchedExePaths.Contains(spec.ExecutablePath))
                {
                    continue;
                }

                var alreadyOpen = initialWindows.Any(w =>
                    string.Equals(w.ExecutablePath, spec.ExecutablePath, StringComparison.OrdinalIgnoreCase));
                if (alreadyOpen)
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

                var res = await Task.Run(() => _processLaunchService.Launch(fallbackAction), cancellationToken);
                launchedExePaths.Add(spec.ExecutablePath);
                actionResults.Add(new ActionStepResult(
                    spec.DisplayName,
                    LaunchActionKind.Exe,
                    res.Success ? ActionStepStatus.Executed : ActionStepStatus.Failed,
                    res.Message));
            }
        }

        // 3. Ограниченное ожидание появления целевых окон и размещение.
        var windowResults = new List<WindowRestoreItemResult>();
        if (!wasCancelled && preset.Windows.Count > 0)
        {
            progress?.Report("Ожидание появления окон…");
            IReadOnlyList<WindowMatchResult> finalMatches = [];
            var deadline = DateTime.UtcNow + DefaultWindowWaitTimeout;

            while (true)
            {
                var liveWindows = await Task.Run(() => _windowDiscovery.DiscoverUserWindows(), CancellationToken.None);
                finalMatches = _matcher.Match(preset.Windows, liveWindows);

                var allFound = finalMatches.All(m => m.Status != WindowMatchStatus.NotFound);
                if (allFound || DateTime.UtcNow >= deadline || cancellationToken.IsCancellationRequested)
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
                windowResults.AddRange(_placementService.ApplyMatches(finalMatches, monitors));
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
}
