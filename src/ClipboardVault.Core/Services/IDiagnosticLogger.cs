namespace ClipboardVault.Core.Services;

/// <summary>
/// Безопасное диагностическое логирование без записи пользовательских данных, паролей или ключей.
/// </summary>
public interface IDiagnosticLogger
{
    void LogError(string stage, Exception exception);
}
