using System.IO;
using ClipboardVault.Core.Services;
using ClipboardVault.Infrastructure.Vault;

namespace ClipboardVault.Infrastructure.Services;

/// <summary>
/// Безопасный диагностический логгер: фиксирует только время, этап и тип/код ошибки без пользовательских данных.
/// </summary>
public static class SafeDiagnosticLogger
{
    private const long MaxLogSizeBytes = 1024 * 1024;
    private static readonly object SyncLock = new();

    private static string LogFilePath => Path.Combine(VaultStoragePaths.AppDataRoot, "Logs", "app.log");

    public static IDiagnosticLogger Instance { get; } = new Adapter();

    public static void LogError(string stage, Exception exception)
    {
        WriteLine($"[ERROR] stage={stage} type={exception.GetType().FullName} hresult=0x{exception.HResult:X8}");
    }

    public static void LogEvent(string stage, string details)
    {
        WriteLine($"[INFO] stage={stage} {details}");
    }

    private static void WriteLine(string content)
    {
        try
        {
            lock (SyncLock)
            {
                string? dir = Path.GetDirectoryName(LogFilePath);
                if (!string.IsNullOrEmpty(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                if (File.Exists(LogFilePath) && new FileInfo(LogFilePath).Length > MaxLogSizeBytes)
                {
                    File.Delete(LogFilePath);
                }

                string line = $"{DateTimeOffset.UtcNow:O} {content}{Environment.NewLine}";
                File.AppendAllText(LogFilePath, line);
            }
        }
        catch
        {
            // Ошибка записи диагностического лога не должна прерывать работу приложения.
        }
    }

    private sealed class Adapter : IDiagnosticLogger
    {
        void IDiagnosticLogger.LogError(string stage, Exception exception) =>
            SafeDiagnosticLogger.LogError(stage, exception);
    }
}
