using System.Text.Json.Serialization;
using System.Windows.Media;

namespace DesktopPresets.App.Models;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum WindowShowState
{
    Normal,
    Maximized,
    Minimized
}

/// <summary>
/// Координаты и размеры окна относительно рабочей области монитора (0..1).
/// </summary>
public sealed class RelativeBounds
{
    public double X { get; set; }
    public double Y { get; set; }
    public double Width { get; set; }
    public double Height { get; set; }
}

/// <summary>
/// Сохранённая спецификация окна в пресете.
/// </summary>
public sealed class WindowSpec
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string DisplayName { get; set; } = string.Empty;
    public string? LaunchActionId { get; set; }
    public string ExecutablePath { get; set; } = string.Empty;
    public string ProcessName { get; set; } = string.Empty;
    public string ClassName { get; set; } = string.Empty;
    public string TitleHint { get; set; } = string.Empty;
    public string MonitorDeviceName { get; set; } = string.Empty;
    public RelativeBounds WorkAreaRelativeBounds { get; set; } = new();
    public WindowShowState ShowState { get; set; } = WindowShowState.Normal;
    public bool AutoLaunchIfMissing { get; set; } = true;

    [JsonIgnore]
    public string ShowStateText => ShowState switch
    {
        WindowShowState.Maximized => "Максимизировано",
        WindowShowState.Minimized => "Свёрнуто",
        _ => "Обычное"
    };

    [JsonIgnore]
    public string? FriendlyMonitorName { get; set; }

    [JsonIgnore]
    public string MonitorDisplay => !string.IsNullOrWhiteSpace(FriendlyMonitorName)
        ? FriendlyMonitorName
        : string.IsNullOrWhiteSpace(MonitorDeviceName)
            ? "Основной монитор"
            : MonitorDeviceName.Replace(@"\\.\", "", StringComparison.Ordinal);
}

/// <summary>
/// Живое окно, обнаруженное на рабочем столе (для мастера снимка и сопоставления).
/// </summary>
public sealed class DiscoveredWindow
{
    public IntPtr Hwnd { get; init; }
    public uint ProcessId { get; init; }
    public string Title { get; init; } = string.Empty;
    public string ProcessName { get; init; } = string.Empty;
    public string ExecutablePath { get; init; } = string.Empty;
    public string ClassName { get; init; } = string.Empty;
    public string MonitorDeviceName { get; init; } = string.Empty;
    public string MonitorLabel { get; init; } = string.Empty;
    public RelativeBounds WorkAreaRelativeBounds { get; init; } = new();
    public WindowShowState ShowState { get; init; } = WindowShowState.Normal;
    public ImageSource? Icon { get; init; }
    public bool IsAccessDenied { get; init; }

    // Редактируемые поля в мастере снимка
    public bool IsSelected { get; set; } = true;
    public bool AutoLaunchIfMissing { get; set; } = true;
    public string DisplayName { get; set; } = string.Empty;
    public string LaunchPath { get; set; } = string.Empty;
    public string LaunchArguments { get; set; } = string.Empty;
    public string LaunchWorkingDirectory { get; set; } = string.Empty;
    public string LaunchDisplayName { get; set; } = string.Empty;
    public string LaunchNote { get; set; } = string.Empty;
    public LaunchAction? ManualAction { get; init; }

    public string ShowStateText => ShowState switch
    {
        WindowShowState.Maximized => "Максимизировано",
        WindowShowState.Minimized => "Свёрнуто",
        _ => "Обычное"
    };

    public string LaunchDisplayText
    {
        get
        {
            if (ManualAction is not null)
            {
                return $"{ManualAction.KindDisplay}: {ManualAction.TargetDisplay}";
            }

            var fileName = string.IsNullOrWhiteSpace(LaunchPath)
                ? "(не указано)"
                : System.IO.Path.GetFileName(LaunchPath);
            return string.IsNullOrWhiteSpace(LaunchNote) ? fileName : $"{fileName} ({LaunchNote})";
        }
    }

    public WindowSpec ToWindowSpec() => new()
    {
        Id = Guid.NewGuid().ToString("N"),
        DisplayName = string.IsNullOrWhiteSpace(DisplayName) ? Title : DisplayName.Trim(),
        ExecutablePath = ExecutablePath,
        ProcessName = ProcessName,
        ClassName = ClassName,
        TitleHint = Title,
        MonitorDeviceName = MonitorDeviceName,
        WorkAreaRelativeBounds = new RelativeBounds
        {
            X = WorkAreaRelativeBounds.X,
            Y = WorkAreaRelativeBounds.Y,
            Width = WorkAreaRelativeBounds.Width,
            Height = WorkAreaRelativeBounds.Height
        },
        ShowState = ShowState,
        AutoLaunchIfMissing = AutoLaunchIfMissing
    };
}
