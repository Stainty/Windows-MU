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

    public IReadOnlyList<string> Load()
    {
        _presets.Clear();
        var (loaded, warnings) = _repository.LoadAll();
        _presets.AddRange(loaded);
        return warnings;
    }

    public Preset Create(string name, IEnumerable<WindowSpec> windows)
    {
        var now = DateTime.UtcNow;
        var preset = new Preset
        {
            Id = Guid.NewGuid().ToString("N"),
            Name = name.Trim(),
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
            Windows = windows.Select(CloneWindow).ToList()
        };

        _repository.Save(preset);
        _presets.Add(preset);
        SortPresets();
        return preset;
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
        var copy = new Preset
        {
            Id = Guid.NewGuid().ToString("N"),
            Name = newName.Trim(),
            IsInQuickSelector = false,
            QuickSelectorOrder = 0,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
            Windows = source.Windows.Select(CloneWindow).ToList()
        };

        _repository.Save(copy);
        _presets.Add(copy);
        SortPresets();
        return copy;
    }

    public void Delete(Preset preset)
    {
        _repository.Delete(preset.Id);
        _presets.Remove(preset);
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
