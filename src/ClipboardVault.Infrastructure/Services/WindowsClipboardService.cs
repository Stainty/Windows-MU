using System.Collections.Specialized;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using ClipboardVault.Core.Services;

namespace ClipboardVault.Infrastructure.Services;

/// <summary>
/// Чтение и запись поддерживаемых форматов системного буфера обмена Windows (текст и CF_HDROP).
/// </summary>
public sealed class WindowsClipboardService : IClipboardService
{
    private const int MaxRetries = 5;
    private const int RetryDelayMs = 50;

    public ClipboardContentReadResult TryGetContent()
    {
        for (int attempt = 0; attempt < MaxRetries; attempt++)
        {
            try
            {
                if (Clipboard.ContainsFileDropList())
                {
                    StringCollection dropList = Clipboard.GetFileDropList();
                    var paths = new List<string>(dropList.Count);
                    foreach (string? item in dropList)
                    {
                        if (!string.IsNullOrWhiteSpace(item))
                        {
                            paths.Add(item);
                        }
                    }

                    if (paths.Count == 0)
                    {
                        return new ClipboardContentReadResult(
                            ClipboardReadStatus.Empty,
                            ErrorMessage: "Список файлов в буфере обмена пуст.");
                    }

                    if (paths.Any(Directory.Exists))
                    {
                        return new ClipboardContentReadResult(
                            ClipboardReadStatus.UnsupportedFormat,
                            ErrorMessage: "Папки не поддерживаются (можно сохранять только локальные файлы).");
                    }

                    if (paths.Any(p => !File.Exists(p)))
                    {
                        return new ClipboardContentReadResult(
                            ClipboardReadStatus.UnsupportedFormat,
                            ErrorMessage: "Один или несколько файлов недоступны или были удалены.");
                    }

                    return new ClipboardContentReadResult(
                        ClipboardReadStatus.Success,
                        ClipboardContentKind.FileGroup,
                        FilePaths: paths);
                }

                if (Clipboard.ContainsText(TextDataFormat.UnicodeText) || Clipboard.ContainsText())
                {
                    string text = Clipboard.GetText(TextDataFormat.UnicodeText);
                    if (string.IsNullOrEmpty(text))
                    {
                        return new ClipboardContentReadResult(
                            ClipboardReadStatus.Empty,
                            ErrorMessage: "Системный буфер обмена пуст.");
                    }

                    return new ClipboardContentReadResult(
                        ClipboardReadStatus.Success,
                        ClipboardContentKind.Text,
                        Text: text);
                }

                IDataObject? dataObject = Clipboard.GetDataObject();
                string[] formats = dataObject?.GetFormats() ?? Array.Empty<string>();
                if (formats.Length == 0)
                {
                    return new ClipboardContentReadResult(
                        ClipboardReadStatus.Empty,
                        ErrorMessage: "Системный буфер обмена пуст.");
                }

                bool hasVirtualFiles = formats.Any(f =>
                    f.Equals("FileGroupDescriptor", StringComparison.OrdinalIgnoreCase) ||
                    f.Equals("FileGroupDescriptorW", StringComparison.OrdinalIgnoreCase));

                return hasVirtualFiles
                    ? new ClipboardContentReadResult(
                        ClipboardReadStatus.UnsupportedFormat,
                        ErrorMessage: "Виртуальные файлы из браузеров и облачных клиентов не поддерживаются.")
                    : new ClipboardContentReadResult(
                        ClipboardReadStatus.UnsupportedFormat,
                        ErrorMessage: "Содержимое буфера обмена не поддерживается (поддерживаются текст и локальные файлы).");
            }
            catch (ExternalException) when (attempt < MaxRetries - 1)
            {
                Thread.Sleep(RetryDelayMs);
            }
            catch (ExternalException)
            {
                return new ClipboardContentReadResult(
                    ClipboardReadStatus.Busy,
                    ErrorMessage: "Буфер обмена временно занят другим приложением. Повторите попытку.");
            }
        }

        return new ClipboardContentReadResult(
            ClipboardReadStatus.Busy,
            ErrorMessage: "Буфер обмена временно занят другим приложением.");
    }

    public ClipboardTextReadResult TryGetText()
    {
        ClipboardContentReadResult content = TryGetContent();
        if (content.Status == ClipboardReadStatus.Success && content.Kind == ClipboardContentKind.Text)
        {
            return new ClipboardTextReadResult(ClipboardReadStatus.Success, Text: content.Text);
        }

        return new ClipboardTextReadResult(
            content.Status == ClipboardReadStatus.Success ? ClipboardReadStatus.UnsupportedFormat : content.Status,
            ErrorMessage: content.ErrorMessage ?? "Буфер обмена не содержит текст.");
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

    public ClipboardWriteResult TrySetFileDropList(IReadOnlyList<string> filePaths)
    {
        if (filePaths.Count == 0)
        {
            return new ClipboardWriteResult(false, "Список файлов для вставки пуст.");
        }

        var dropList = new StringCollection();
        foreach (string path in filePaths)
        {
            dropList.Add(path);
        }

        for (int attempt = 0; attempt < MaxRetries; attempt++)
        {
            try
            {
                Clipboard.SetFileDropList(dropList);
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
                    "Не удалось поместить файлы в буфер обмена: он занят другим приложением.");
            }
        }

        return new ClipboardWriteResult(false, "Буфер обмена временно недоступен.");
    }

    public bool TryGetCurrentFileDropPaths(out IReadOnlyList<string>? filePaths)
    {
        for (int attempt = 0; attempt < MaxRetries; attempt++)
        {
            try
            {
                if (!Clipboard.ContainsFileDropList())
                {
                    filePaths = null;
                    return true;
                }

                StringCollection dropList = Clipboard.GetFileDropList();
                var paths = new List<string>(dropList.Count);
                foreach (string? item in dropList)
                {
                    if (!string.IsNullOrWhiteSpace(item))
                    {
                        paths.Add(item);
                    }
                }

                filePaths = paths;
                return true;
            }
            catch (ExternalException) when (attempt < MaxRetries - 1)
            {
                Thread.Sleep(RetryDelayMs);
            }
            catch (ExternalException ex)
            {
                SafeDiagnosticLogger.LogError("clipboard-get-filedrop", ex);
                filePaths = null;
                return false;
            }
        }

        filePaths = null;
        return false;
    }

    public void ClearIfContainsPathsUnder(string rootDirectory)
    {
        if (!TryGetCurrentFileDropPaths(out IReadOnlyList<string>? paths) || paths is null || paths.Count == 0)
        {
            return;
        }

        string normalizedRoot = Path.GetFullPath(rootDirectory).TrimEnd(Path.DirectorySeparatorChar)
            + Path.DirectorySeparatorChar;

        bool referencesRoot = paths.Any(p =>
        {
            try
            {
                return Path.GetFullPath(p).StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        });

        if (!referencesRoot)
        {
            return;
        }

        for (int attempt = 0; attempt < MaxRetries; attempt++)
        {
            try
            {
                Clipboard.Clear();
                return;
            }
            catch (ExternalException) when (attempt < MaxRetries - 1)
            {
                Thread.Sleep(RetryDelayMs);
            }
            catch (ExternalException ex)
            {
                SafeDiagnosticLogger.LogError("clipboard-clear-staging", ex);
                return;
            }
        }
    }
}
