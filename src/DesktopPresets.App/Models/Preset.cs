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

    public string SummaryText => $"{Name} ({Windows.Count} {FormatWindowWord(Windows.Count)})";

    private static string FormatWindowWord(int count)
    {
        var mod100 = count % 100;
        if (mod100 is >= 11 and <= 19)
        {
            return "окон";
        }

        return (count % 10) switch
        {
            1 => "окно",
            2 or 3 or 4 => "окна",
            _ => "окон"
        };
    }
}
