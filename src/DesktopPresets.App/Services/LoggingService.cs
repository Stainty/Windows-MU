using System.IO;

namespace DesktopPresets.App.Services;

/// <summary>
/// Локальный журнал событий с ограничением размера файла (без содержимого окон и личных данных).
/// </summary>
public static class LoggingService
{
    private const long MaxLogBytes = 512 * 1024;
    private static readonly object Sync = new();

    public static string LogFilePath => Path.Combine(AppPaths.LogsDirectory, "app.log");

    public static void Info(string message) => Write("INFO", message);
    public static void Warn(string message) => Write("WARN", message);
    public static void Error(string message, Exception? ex = null)
    {
        var text = ex is null ? message : $"{message} | {ex.GetType().Name}: {ex.Message}";
        Write("ERROR", text);
    }

    private static void Write(string level, string message)
    {
        try
        {
            lock (Sync)
            {
                Directory.CreateDirectory(AppPaths.LogsDirectory);
                RotateIfNeeded();

                var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{level}] {message}{Environment.NewLine}";
                File.AppendAllText(LogFilePath, line);
            }
        }
        catch
        {
            // Ошибка логирования не должна ломать работу приложения.
        }
    }

    private static void RotateIfNeeded()
    {
        if (!File.Exists(LogFilePath))
        {
            return;
        }

        var info = new FileInfo(LogFilePath);
        if (info.Length < MaxLogBytes)
        {
            return;
        }

        var archivePath = LogFilePath + ".1";
        File.Move(LogFilePath, archivePath, overwrite: true);
    }
}
