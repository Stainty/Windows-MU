using System.Text.Json.Serialization;

namespace DesktopPresets.App.Models;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum LaunchActionKind
{
    Exe,
    Bat,
    Url
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum UrlBrowser
{
    Default,
    Chrome,
    Edge,
    Firefox
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum LaunchWindowStyle
{
    Default,
    Normal,
    Maximized,
    Minimized
}

/// <summary>
/// Упорядоченное действие запуска в пресете (EXE, BAT или HTTP/HTTPS URL).
/// </summary>
public sealed class LaunchAction
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public LaunchActionKind Kind { get; set; } = LaunchActionKind.Exe;

    // Для EXE и BAT
    public string Path { get; set; } = string.Empty;
    public string Arguments { get; set; } = string.Empty;
    public string WorkingDirectory { get; set; } = string.Empty;
    public bool LaunchIfMissing { get; set; } = true;
    public LaunchWindowStyle WindowStyle { get; set; } = LaunchWindowStyle.Default;

    // Для URL
    public string Name { get; set; } = string.Empty;
    public string Url { get; set; } = string.Empty;
    public UrlBrowser Browser { get; set; } = UrlBrowser.Default;

    // Общая задержка после старта действия перед следующим шагом
    public int DelayAfterMs { get; set; }

    [JsonIgnore]
    public string KindDisplay => Kind switch
    {
        LaunchActionKind.Exe => "EXE",
        LaunchActionKind.Bat => "BAT",
        LaunchActionKind.Url => "URL",
        _ => Kind.ToString()
    };

    [JsonIgnore]
    public string TitleDisplay => Kind switch
    {
        LaunchActionKind.Url => string.IsNullOrWhiteSpace(Name) ? Url : Name,
        _ => string.IsNullOrWhiteSpace(Name) ? System.IO.Path.GetFileName(Path) : Name
    };

    [JsonIgnore]
    public string TargetDisplay => Kind switch
    {
        LaunchActionKind.Url => $"{Url} ({FormatBrowser(Browser)})",
        _ => string.IsNullOrWhiteSpace(Arguments) ? Path : $"{Path} {Arguments}"
    };

    [JsonIgnore]
    public string DelayDisplay => $"{DelayAfterMs / 1000.0:0.##} с";

    private static string FormatBrowser(UrlBrowser browser) => browser switch
    {
        UrlBrowser.Default => "По умолчанию",
        UrlBrowser.Chrome => "Google Chrome",
        UrlBrowser.Edge => "Microsoft Edge",
        UrlBrowser.Firefox => "Mozilla Firefox",
        _ => browser.ToString()
    };
}
