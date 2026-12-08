namespace ClipboardVault.Core.Services;

/// <summary>
/// Управление жизненным циклом временных расшифрованных файлов для вставки через CF_HDROP.
/// </summary>
public interface ITemporaryFileService : IDisposable
{
    string CreateStagingDirectory();

    void TrackActiveStagingDirectory(string stagingDirectory);

    void CleanupStaleDirectoriesOnStartup(IReadOnlyList<string>? currentClipboardFiles);

    void CleanupAllOnLockOrExit();
}
