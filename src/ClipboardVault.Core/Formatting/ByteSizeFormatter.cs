namespace ClipboardVault.Core.Formatting;

/// <summary>
/// Единое форматирование размеров данных для интерфейса.
/// </summary>
public static class ByteSizeFormatter
{
    public static string Format(long bytes)
    {
        if (bytes < 1024)
        {
            return $"{bytes} Б";
        }

        double kb = bytes / 1024.0;
        if (kb < 1024)
        {
            return $"{kb:F1} КБ";
        }

        double mb = kb / 1024.0;
        return $"{mb:F2} МБ";
    }
}
