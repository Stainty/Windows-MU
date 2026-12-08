using System.IO;

namespace ClipboardVault.Infrastructure.IO;

/// <summary>
/// Общие утилиты атомарной записи и безопасного best-effort удаления файлов.
/// </summary>
internal static class AtomicFileHelper
{
    public static void WriteAllBytesAtomically(string targetPath, byte[] data)
    {
        string tempPath = targetPath + ".tmp";
        try
        {
            using (var fs = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                fs.Write(data, 0, data.Length);
                fs.Flush(flushToDisk: true);
            }

            File.Move(tempPath, targetPath, overwrite: true);
        }
        catch
        {
            TryDeleteFile(tempPath);
            throw;
        }
    }

    public static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // Best-effort cleanup.
        }
    }
}
