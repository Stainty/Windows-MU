namespace DesktopPresets.App.Models;

/// <summary>
/// Модель сохранённого рабочего пространства (пресета).
/// </summary>
public sealed class Preset
{
    public const int CurrentSchemaVersion = 1;

    public int SchemaVersion { get; set; } = CurrentSchemaVersion;
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = string.Empty;
    public bool IsInQuickSelector { get; set; }
    public int QuickSelectorOrder { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
    public List<LaunchAction> LaunchActions { get; set; } = [];
    public List<WindowSpec> Windows { get; set; } = [];

    public string SummaryText
    {
        get
        {
            if (Windows.Count == 0 && LaunchActions.Count > 0)
            {
                return $"{Name} ({LaunchActions.Count} {FormatActionWord(LaunchActions.Count)})";
            }

            if (Windows.Count > 0 && LaunchActions.Count > 0)
            {
                return $"{Name} ({Windows.Count} {FormatWindowWord(Windows.Count)}, {LaunchActions.Count} {FormatActionWord(LaunchActions.Count)})";
            }

            return $"{Name} ({Windows.Count} {FormatWindowWord(Windows.Count)})";
        }
    }

    public string QuickSelectorSubtitle
    {
        get
        {
            if (Windows.Count == 0 && LaunchActions.Count > 0)
            {
                return $"{LaunchActions.Count} {FormatActionWord(LaunchActions.Count)}";
            }

            if (Windows.Count > 0 && LaunchActions.Count > 0)
            {
                return $"{Windows.Count} {FormatWindowWord(Windows.Count)} • {LaunchActions.Count} {FormatActionWord(LaunchActions.Count)}";
            }

            return $"{Windows.Count} {FormatWindowWord(Windows.Count)}";
        }
    }

    private static string FormatWindowWord(int count)
    {
        var mod100 = count % 100;
        if (mod100 is >= 11 and <= 19) return "окон";
        return (count % 10) switch
        {
            1 => "окно",
            2 or 3 or 4 => "окна",
            _ => "окон"
        };
    }

    private static string FormatActionWord(int count)
    {
        var mod100 = count % 100;
        if (mod100 is >= 11 and <= 19) return "действий";
        return (count % 10) switch
        {
            1 => "действие",
            2 or 3 or 4 => "действия",
            _ => "действий"
        };
    }
}
