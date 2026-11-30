using System.Runtime.InteropServices;
using System.Windows.Forms;
using ClipboardVault.Core.Services;

namespace ClipboardVault.Infrastructure.Services;

/// <summary>
/// Чтение и запись Unicode-текста в системный буфер обмена Windows с повторными попытками.
/// </summary>
public sealed class WindowsClipboardService : IClipboardService
{
    private const int MaxRetries = 5;
    private const int RetryDelayMs = 50;

    public ClipboardTextReadResult TryGetText()
    {
        for (int attempt = 0; attempt < MaxRetries; attempt++)
        {
            try
            {
                if (Clipboard.ContainsText(TextDataFormat.UnicodeText) || Clipboard.ContainsText())
                {
                    string text = Clipboard.GetText(TextDataFormat.UnicodeText);
                    if (string.IsNullOrEmpty(text))
                    {
                        return new ClipboardTextReadResult(
                            ClipboardReadStatus.Empty,
                            ErrorMessage: "Системный буфер обмена пуст.");
                    }

                    return new ClipboardTextReadResult(ClipboardReadStatus.Success, Text: text);
                }

                IDataObject? dataObject = Clipboard.GetDataObject();
                bool hasAnyFormat = dataObject is not null && dataObject.GetFormats().Length > 0;

                return hasAnyFormat
                    ? new ClipboardTextReadResult(
                        ClipboardReadStatus.UnsupportedFormat,
                        ErrorMessage: "Содержимое буфера обмена не поддерживается (на текущем этапе поддерживается только текст).")
                    : new ClipboardTextReadResult(
                        ClipboardReadStatus.Empty,
                        ErrorMessage: "Системный буфер обмена пуст.");
            }
            catch (ExternalException) when (attempt < MaxRetries - 1)
            {
                Thread.Sleep(RetryDelayMs);
            }
            catch (ExternalException)
            {
                return new ClipboardTextReadResult(
                    ClipboardReadStatus.Busy,
                    ErrorMessage: "Буфер обмена временно занят другим приложением. Повторите попытку.");
            }
        }

        return new ClipboardTextReadResult(
            ClipboardReadStatus.Busy,
            ErrorMessage: "Буфер обмена временно занят другим приложением.");
    }

    public ClipboardWriteResult TrySetText(string text)
    {
        for (int attempt = 0; attempt < MaxRetries; attempt++)
        {
            try
            {
                Clipboard.SetText(text, TextDataFormat.UnicodeText);
                return new ClipboardWriteResult(true);
            }
            catch (ExternalException) when (attempt < MaxRetries - 1)
            {
                Thread.Sleep(RetryDelayMs);
            }
            catch (ExternalException)
            {
                return new ClipboardWriteResult(
                    false,
                    "Не удалось записать текст в буфер обмена: он занят другим приложением.");
            }
        }

        return new ClipboardWriteResult(false, "Буфер обмена временно недоступен.");
    }
}
