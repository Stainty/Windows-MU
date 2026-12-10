using DesktopPresets.App.Models;

namespace DesktopPresets.App.Services;

/// <summary>
/// Управление коллекцией пресетов: создание, переименование, дублирование, удаление.
/// </summary>
public sealed class PresetManager
{
    private readonly PresetRepository _repository;
    private readonly List<Preset> _presets = [];

    public PresetManager(PresetRepository repository)
    {
        _repository = repository;
    }

    public IReadOnlyList<Preset> Presets => _presets;

    public event Action<Preset>? PresetCreated;
    public event Action<Preset>? PresetDeleted;

    public IReadOnlyList<string> Load()
    {
        _presets.Clear();
        var (loaded, warnings) = _repository.LoadAll();
        _presets.AddRange(loaded);
        return warnings;
    }

    public Preset CreateFromSnapshot(string name, IEnumerable<DiscoveredWindow> selectedWindows)
    {
        var windowList = new List<WindowSpec>();
        var actions = new List<LaunchAction>();
        var actionByPath = new Dictionary<string, LaunchAction>(StringComparer.OrdinalIgnoreCase);

        foreach (var discovered in selectedWindows)
        {
            if (discovered.ManualAction is not null)
            {
                var manual = discovered.ManualAction;
                var manualName = !string.IsNullOrWhiteSpace(discovered.DisplayName)
                    ? discovered.DisplayName.Trim()
                    : manual.Name;
                actions.Add(new LaunchAction
                {
                    Id = Guid.NewGuid().ToString("N"),
                    Kind = manual.Kind,
                    Path = manual.Path,
                    Arguments = manual.Arguments,
                    WorkingDirectory = manual.WorkingDirectory,
                    LaunchIfMissing = manual.LaunchIfMissing,
                    WindowStyle = manual.WindowStyle,
                    Name = manualName,
                    Url = manual.Url,
                    Browser = manual.Browser,
                    DelayAfterMs = manual.DelayAfterMs
                });
                continue;
            }

            var win = discovered.ToWindowSpec();
            var launchPath = !string.IsNullOrWhiteSpace(discovered.LaunchPath)
                ? discovered.LaunchPath
                : win.ExecutablePath;
            var launchArgs = discovered.LaunchArguments ?? string.Empty;
            var actionKey = $"{launchPath}|{launchArgs}";

            if (win.AutoLaunchIfMissing && !string.IsNullOrWhiteSpace(launchPath))
            {
                if (!actionByPath.TryGetValue(actionKey, out var action))
                {
                    var ext = System.IO.Path.GetExtension(launchPath);
                    var isBat = string.Equals(ext, ".bat", StringComparison.OrdinalIgnoreCase) ||
                                string.Equals(ext, ".cmd", StringComparison.OrdinalIgnoreCase);
                    var actionName = !string.IsNullOrWhiteSpace(discovered.LaunchDisplayName)
                        ? discovered.LaunchDisplayName
                        : System.IO.Path.GetFileNameWithoutExtension(launchPath);
                    var workingDir = !string.IsNullOrWhiteSpace(discovered.LaunchWorkingDirectory)
                        ? discovered.LaunchWorkingDirectory
                        : System.IO.Path.GetDirectoryName(launchPath) ?? string.Empty;

                    action = new LaunchAction
                    {
                        Id = Guid.NewGuid().ToString("N"),
                        Kind = isBat ? LaunchActionKind.Bat : LaunchActionKind.Exe,
                        Name = actionName,
                        Path = launchPath,
                        Arguments = launchArgs,
                        WorkingDirectory = workingDir,
                        LaunchIfMissing = !isBat,
                        WindowStyle = discovered.ShowState switch
                        {
                            WindowShowState.Minimized => LaunchWindowStyle.Minimized,
                            WindowShowState.Maximized => LaunchWindowStyle.Maximized,
                            _ => LaunchWindowStyle.Default
                        },
                        DelayAfterMs = 500
                    };
                    actionByPath[actionKey] = action;
                    actions.Add(action);
                }

                win.LaunchActionId = action.Id;
            }

            windowList.Add(win);
        }

        var now = DateTime.UtcNow;
        var (pinInQuickSelector, quickOrder) = GetDefaultQuickSelectorPlacement();
        var preset = new Preset
        {
            Id = Guid.NewGuid().ToString("N"),
            Name = name.Trim(),
            IsInQuickSelector = pinInQuickSelector,
            QuickSelectorOrder = quickOrder,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
            LaunchActions = actions,
            Windows = windowList
        };

        _repository.Save(preset);
        _presets.Add(preset);
        SortPresets();
        PresetCreated?.Invoke(preset);
        return preset;
    }

    public Preset Create(string name, IEnumerable<WindowSpec> windows)
    {
        var now = DateTime.UtcNow;
        var (pinInQuickSelector, quickOrder) = GetDefaultQuickSelectorPlacement();
        var preset = new Preset
        {
            Id = Guid.NewGuid().ToString("N"),
            Name = name.Trim(),
            IsInQuickSelector = pinInQuickSelector,
            QuickSelectorOrder = quickOrder,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
            Windows = windows.Select(CloneWindow).ToList()
        };

        _repository.Save(preset);
        _presets.Add(preset);
        SortPresets();
        PresetCreated?.Invoke(preset);
        return preset;
    }

    private (bool IsInQuickSelector, int Order) GetDefaultQuickSelectorPlacement()
    {
        var pinned = _presets.Where(p => p.IsInQuickSelector).ToList();
        if (pinned.Count >= 9)
        {
            return (false, 0);
        }

        var nextOrder = pinned.Count > 0 ? pinned.Max(p => p.QuickSelectorOrder) + 1 : 0;
        return (true, nextOrder);
    }

    public void Rename(Preset preset, string newName)
    {
        preset.Name = newName.Trim();
        _repository.Save(preset);
        SortPresets();
    }

    public Preset Duplicate(Preset source, string newName)
    {
        var now = DateTime.UtcNow;
        var actionIdMap = new Dictionary<string, string>(StringComparer.Ordinal);
        var clonedActions = new List<LaunchAction>();

        foreach (var act in source.LaunchActions)
        {
            var newId = Guid.NewGuid().ToString("N");
            actionIdMap[act.Id] = newId;
            clonedActions.Add(new LaunchAction
            {
                Id = newId,
                Kind = act.Kind,
                Path = act.Path,
                Arguments = act.Arguments,
                WorkingDirectory = act.WorkingDirectory,
                LaunchIfMissing = act.LaunchIfMissing,
                WindowStyle = act.WindowStyle,
                Name = act.Name,
                Url = act.Url,
                Browser = act.Browser,
                DelayAfterMs = act.DelayAfterMs
            });
        }

        var clonedWindows = source.Windows.Select(w =>
        {
            var cw = CloneWindow(w);
            if (!string.IsNullOrEmpty(w.LaunchActionId) && actionIdMap.TryGetValue(w.LaunchActionId, out var mappedId))
            {
                cw.LaunchActionId = mappedId;
            }
            return cw;
        }).ToList();

        var copy = new Preset
        {
            Id = Guid.NewGuid().ToString("N"),
            Name = newName.Trim(),
            IsInQuickSelector = false,
            QuickSelectorOrder = 0,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
            LaunchActions = clonedActions,
            Windows = clonedWindows
        };

        _repository.Save(copy);
        _presets.Add(copy);
        SortPresets();
        PresetCreated?.Invoke(copy);
        return copy;
    }

    public void Delete(Preset preset)
    {
        _repository.Delete(preset.Id);
        _presets.Remove(preset);
        PresetDeleted?.Invoke(preset);
    }

    public void RemoveWindow(Preset preset, WindowSpec window)
    {
        if (preset.Windows.Remove(window))
        {
            _repository.Save(preset);
        }
    }

    public void Save(Preset preset)
    {
        _repository.Save(preset);
    }

    private void SortPresets()
    {
        _presets.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
    }

    private static WindowSpec CloneWindow(WindowSpec w) => new()
    {
        Id = Guid.NewGuid().ToString("N"),
        DisplayName = w.DisplayName,
        LaunchActionId = w.LaunchActionId,
        ExecutablePath = w.ExecutablePath,
        ProcessName = w.ProcessName,
        ClassName = w.ClassName,
        TitleHint = w.TitleHint,
        MonitorDeviceName = w.MonitorDeviceName,
        WorkAreaRelativeBounds = new RelativeBounds
        {
            X = w.WorkAreaRelativeBounds.X,
            Y = w.WorkAreaRelativeBounds.Y,
            Width = w.WorkAreaRelativeBounds.Width,
            Height = w.WorkAreaRelativeBounds.Height
        },
        ShowState = w.ShowState,
        AutoLaunchIfMissing = w.AutoLaunchIfMissing
    };
}
