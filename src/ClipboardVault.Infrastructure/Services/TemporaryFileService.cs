using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using ClipboardVault.Core.Services;
using ClipboardVault.Infrastructure.Vault;

namespace ClipboardVault.Infrastructure.Services;

/// <summary>
/// Управляет временными расшифрованными копиями файлов для CF_HDROP и их отложенной очисткой.
/// </summary>
public sealed class TemporaryFileService : ITemporaryFileService
{
    private const int WmClipboardUpdate = 0x031D;
    private static readonly TimeSpan CleanupDelay = TimeSpan.FromSeconds(5);

    private readonly IClipboardService _clipboardService;
    private readonly ClipboardListenerWindow _listenerWindow;
    private string? _activeStagingDirectory;
    private bool _disposed;

    public TemporaryFileService(IClipboardService clipboardService)
    {
        _clipboardService = clipboardService;
        _listenerWindow = new ClipboardListenerWindow(OnClipboardUpdated);
    }

    public string CreateStagingDirectory()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        VaultStoragePaths.EnsureTempRootCreated();
        string dir = Path.Combine(VaultStoragePaths.TempDirectory, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    public void TrackActiveStagingDirectory(string stagingDirectory)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        string? previous = _activeStagingDirectory;
        _activeStagingDirectory = stagingDirectory;

        if (!string.IsNullOrEmpty(previous) &&
            !string.Equals(previous, stagingDirectory, StringComparison.OrdinalIgnoreCase))
        {
            ScheduleDirectoryDeletion(previous);
        }
    }

    public void CleanupStaleDirectoriesOnStartup(IReadOnlyList<string>? currentClipboardFiles)
    {
        if (!Directory.Exists(VaultStoragePaths.TempDirectory))
        {
            return;
        }

        foreach (string dir in Directory.EnumerateDirectories(VaultStoragePaths.TempDirectory))
        {
            if (IsDirectoryReferencedByClipboard(dir, currentClipboardFiles))
            {
                _activeStagingDirectory = dir;
                continue;
            }

            TryDeleteDirectory(dir);
        }
    }

    public void CleanupAllOnLockOrExit()
    {
        _activeStagingDirectory = null;
        _clipboardService.ClearIfContainsPathsUnder(VaultStoragePaths.TempDirectory);

        if (!Directory.Exists(VaultStoragePaths.TempDirectory))
        {
            return;
        }

        foreach (string dir in Directory.EnumerateDirectories(VaultStoragePaths.TempDirectory))
        {
            TryDeleteDirectory(dir);
        }
    }

    private void OnClipboardUpdated()
    {
        if (_disposed || string.IsNullOrEmpty(_activeStagingDirectory))
        {
            return;
        }

        // Если буфер обмена временно занят другим процессом, не удаляем активные файлы преждевременно.
        if (!_clipboardService.TryGetCurrentFileDropPaths(out IReadOnlyList<string>? currentFiles))
        {
            return;
        }

        if (!IsDirectoryReferencedByClipboard(_activeStagingDirectory, currentFiles))
        {
            string dirToDelete = _activeStagingDirectory;
            _activeStagingDirectory = null;
            ScheduleDirectoryDeletion(dirToDelete);
        }
    }

    private static bool IsDirectoryReferencedByClipboard(string directoryPath, IReadOnlyList<string>? clipboardFiles)
    {
        if (clipboardFiles is null || clipboardFiles.Count == 0)
        {
            return false;
        }

        string normalizedDir = Path.GetFullPath(directoryPath).TrimEnd(Path.DirectorySeparatorChar)
            + Path.DirectorySeparatorChar;

        return clipboardFiles.Any(file =>
        {
            try
            {
                string full = Path.GetFullPath(file);
                return full.StartsWith(normalizedDir, StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        });
    }

    private static void ScheduleDirectoryDeletion(string directoryPath)
    {
        _ = Task.Run(async () =>
        {
            await Task.Delay(CleanupDelay).ConfigureAwait(false);
            TryDeleteDirectory(directoryPath);
        });
    }

    private static void TryDeleteDirectory(string directoryPath)
    {
        try
        {
            if (Directory.Exists(directoryPath))
            {
                Directory.Delete(directoryPath, recursive: true);
            }
        }
        catch (Exception ex)
        {
            SafeDiagnosticLogger.LogError("temp-dir-delete", ex);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _listenerWindow.Dispose();
        CleanupAllOnLockOrExit();
    }

    private sealed class ClipboardListenerWindow : NativeWindow, IDisposable
    {
        private static readonly IntPtr HwndMessage = new(-3);
        private readonly Action _onClipboardUpdated;
        private bool _listening;

        public ClipboardListenerWindow(Action onClipboardUpdated)
        {
            _onClipboardUpdated = onClipboardUpdated;
            CreateHandle(new CreateParams
            {
                Caption = "ClipboardVaultStagingWatcher",
                Parent = HwndMessage
            });

            if (Handle != IntPtr.Zero)
            {
                _listening = NativeMethods.AddClipboardFormatListener(Handle);
            }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WmClipboardUpdate)
            {
                _onClipboardUpdated();
                return;
            }

            base.WndProc(ref m);
        }

        public void Dispose()
        {
            if (Handle != IntPtr.Zero)
            {
                if (_listening)
                {
                    NativeMethods.RemoveClipboardFormatListener(Handle);
                    _listening = false;
                }

                DestroyHandle();
            }
        }
    }

    private static class NativeMethods
    {
        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool AddClipboardFormatListener(IntPtr hwnd);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool RemoveClipboardFormatListener(IntPtr hwnd);
    }
}
