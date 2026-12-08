using System.ComponentModel;
using System.Windows;
using System.Windows.Media;
using ClipboardVault.Core.Formatting;
using ClipboardVault.Core.History;

namespace ClipboardVault.App.Models;

/// <summary>
/// Общая модель отображения записи истории в HistoryWindow и QuickClipboardWindow.
/// </summary>
public sealed class EntryListItem : INotifyPropertyChanged
{
    private static readonly Brush TextBadgeBrush = new SolidColorBrush(Color.FromRgb(37, 99, 235));
    private static readonly Brush FileBadgeBrush = new SolidColorBrush(Color.FromRgb(13, 148, 136));
    private bool _isSelected;

    public ClipboardEntry Entry { get; }
    public string TypeLabel { get; }
    public Brush TypeBadgeBrush { get; }
    public Visibility PinBadgeVisibility { get; }
    public string DateDisplay { get; }
    public string TimeDisplay { get; }
    public string SizeDisplay { get; }
    public string PreviewText { get; }

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected != value)
            {
                _isSelected = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected)));
            }
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public EntryListItem(ClipboardEntry entry)
    {
        Entry = entry;
        if (entry.Type == ClipboardEntryType.FileGroup)
        {
            TypeLabel = entry.Files.Count == 1 ? "Файл" : $"Файлы ({entry.Files.Count})";
            TypeBadgeBrush = FileBadgeBrush;
        }
        else
        {
            TypeLabel = "Текст";
            TypeBadgeBrush = TextBadgeBrush;
        }

        DateTimeOffset local = entry.CreatedAtUtc.ToLocalTime();
        PinBadgeVisibility = entry.IsPinned ? Visibility.Visible : Visibility.Collapsed;
        DateDisplay = local.ToString("dd.MM.yyyy HH:mm:ss");
        TimeDisplay = local.ToString("HH:mm");
        SizeDisplay = ByteSizeFormatter.Format(entry.PayloadSizeBytes);
        PreviewText = string.IsNullOrEmpty(entry.PreviewText) ? "(пустая строка)" : entry.PreviewText;
    }
}
