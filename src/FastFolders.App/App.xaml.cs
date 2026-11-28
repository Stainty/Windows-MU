using System;
using System.IO;
using System.Threading;
using System.Windows;
using FastFolders.App.Registration;
using FastFolders.App.Tray;
using FastFolders.App.Views;
using FastFolders.Core.IPC;
using FastFolders.Core.Lifecycle;
using FastFolders.Core.Models;
using FastFolders.Core.Storage;
using WpfMessageBox = System.Windows.MessageBox;

namespace FastFolders.App
{
    public partial class App : System.Windows.Application
    {
        private const string MutexName = "Local\\FastFolders_App_SingleInstance";
        private Mutex? _singleInstanceMutex;
        private TrayIconManager? _trayManager;
        private LibraryManager? _library;
        private DesktopWatcher? _desktopWatcher;
        private IpcServer? _ipcServer;
        private FastFolders.App.Hover.HoverManager? _hoverManager;

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            SetupExceptionHandling();

            // 1. Handle no-op verb immediately
            if (e.Args.Length > 0 && e.Args[0].Equals("--noop", StringComparison.OrdinalIgnoreCase))
            {
                Shutdown(0);
                return;
            }

            // 2. Check if another instance is already running
            bool createdNew;
            _singleInstanceMutex = new Mutex(true, MutexName, out createdNew);

            if (!createdNew)
            {
                // Forward command line arguments to the running instance via IPC
                if (e.Args.Length > 0)
                {
                    string command = e.Args[0].TrimStart('-').ToUpperInvariant();
                    string path = e.Args.Length > 1
                        ? string.Join(" ", e.Args.Skip(1)).Trim().Trim('"')
                        : "";

                    bool sent = IpcClient.Send(new IpcMessage
                    {
                        Command = command,
                        Payload = path
                    });

                    // For CLI arguments (context menu, etc.), NEVER show the informational message box!
                    Shutdown(sent ? 0 : 1);
                    return;
                }

                WpfMessageBox.Show(
                    "FastFolders уже запущен и работает в системном трее (возле часов Windows).",
                    "FastFolders",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);

                Shutdown(0);
                return;
            }

            // 3. Load Config & Verify Library
            var config = ConfigManager.LoadConfig();

            if (string.IsNullOrWhiteSpace(config.LibraryPath) || !Directory.Exists(config.LibraryPath))
            {
                // First Run: Ask user to choose library location
                var firstRun = new FirstRunWindow();
                bool? result = firstRun.ShowDialog();
                if (result != true)
                {
                    Shutdown(0);
                    return;
                }
                config = ConfigManager.LoadConfig();
            }
            else
            {
                // Verify availability (disk disconnected / read-only)
                while (!LibraryManager.CheckLibraryAvailability(config.LibraryPath, out string error))
                {
                    var choice = WpfMessageBox.Show(
                        $"Библиотека FastFolders недоступна:\n{error}\n\nПовторить попытку подключения? (Нажмите \"Да\" для повтора, \"Нет\" для выбора другой папки)",
                        "Библиотека недоступна",
                        MessageBoxButton.YesNo,
                        MessageBoxImage.Warning);

                    if (choice == MessageBoxResult.Yes)
                    {
                        continue;
                    }
                    else
                    {
                        var firstRun = new FirstRunWindow();
                        if (firstRun.ShowDialog() != true)
                        {
                            Shutdown(0);
                            return;
                        }
                        config = ConfigManager.LoadConfig();
                        break;
                    }
                }
            }

            _library = new LibraryManager(config.LibraryPath!);
            _library.CleanupEmptyStorageDirectories();
            _library.Log($"[App] Приложение запущено (PID: {Environment.ProcessId}). Args: {string.Join(" ", e.Args)}");

            // 4. Register Shell Context Menu & ShellNew in Registry, and sync AutoStart
            ShellRegistryManager.RegisterShellIntegration();
            ConfigManager.SyncAutoStart(config.StartWithWindows);

            // 5. Start Desktop Watcher
            _desktopWatcher = new DesktopWatcher(_library);
            _desktopWatcher.FolderCreatedOrInitialized += (id, p) =>
            {
                Dispatcher.InvokeAsync(() =>
                {
                    _hoverManager?.RefreshDesktopFolders();
                    UpdateFolderIcon(id, p);
                });
            };
            _desktopWatcher.FolderRenamed += (id, n) =>
            {
                Dispatcher.InvokeAsync(() =>
                {
                    _hoverManager?.RefreshDesktopFolders();
                    UpdateFolderIcon(id);
                });
            };
            _desktopWatcher.FolderDeleted += (id) =>
            {
                Dispatcher.InvokeAsync(() =>
                {
                    _hoverManager?.RefreshDesktopFolders();
                    try
                    {
                        string ico = Path.Combine(
                            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                            "FastFolders", "Cache", "Icons", $"{id}.ico");
                        if (File.Exists(ico)) File.Delete(ico);
                    }
                    catch { }
                });
            };
            _desktopWatcher.FolderDeletedWithItems += (id, folderName, items) =>
            {
                Dispatcher.InvokeAsync(() =>
                {
                    if (_library == null) return;
                    var res = WpfMessageBox.Show(
                        $"FastFolder \"{folderName}\" удалён, но внутри находилось элементов: {items.Count}.\n\n" +
                        "Удалить также эти файлы из библиотеки FastFolders (в Корзину Windows)?\n\n" +
                        "• Да — удалить файлы в Корзину\n" +
                        "• Нет — оставить файлы в библиотеке",
                        "Удаление содержимого FastFolder",
                        MessageBoxButton.YesNo,
                        MessageBoxImage.Warning);

                    if (res == MessageBoxResult.Yes)
                    {
                        foreach (var item in items)
                        {
                            _library.Storage.DeleteItemSafely(item, out _);
                        }
                        _library.CleanupEmptyStorageDirectories();
                    }
                });
            };
            _desktopWatcher.Start();

            // 6. Start Hover Manager for Desktop Panels
            _hoverManager = new FastFolders.App.Hover.HoverManager(_library, _desktopWatcher);
            _hoverManager.Start();

            InitializeAllDesktopFolderIcons();

            // 7. Start IPC Server for Shell Context Menu actions
            _ipcServer = new IpcServer();
            _ipcServer.MessageReceived += OnIpcMessageReceived;
            _ipcServer.Start();

            // 8. Initialize Tray Icon
            _trayManager = new TrayIconManager();
            _trayManager.ExitRequested += OnExitRequested;
            _trayManager.ExplorerRestarted += () =>
            {
                _library?.Log("[App] Обнаружен перезапуск explorer.exe (TaskbarCreated). Восстановление рабочего стола и значков.");
                _hoverManager?.RefreshDesktopFolders();
            };

            if (!config.HasShownStartupTip)
            {
                _trayManager.ShowNotification(
                    "FastFolders запущен",
                    "Контекстное меню и рабочий стол активны. Нажмите по значку в трее для настроек.",
                    System.Windows.Forms.ToolTipIcon.Info);

                config.HasShownStartupTip = true;
                try { ConfigManager.SaveConfig(config); } catch { }
            }

            // 9. If started with arguments on first instance, handle them
            if (e.Args.Length > 0)
            {
                string command = e.Args[0].TrimStart('-').ToUpperInvariant();
                string path = e.Args.Length > 1
                    ? string.Join(" ", e.Args.Skip(1)).Trim().Trim('"')
                    : "";
                HandleCommand(command, path);
            }
        }

        private void OnIpcMessageReceived(IpcMessage msg)
        {
            _library?.Log($"[IPC] Получено сообщение: Command={msg.Command}, Payload={msg.Payload}");
            Dispatcher.Invoke(() =>
            {
                HandleCommand(msg.Command, msg.Payload);
            });
        }

        private void HandleCommand(string command, string path)
        {
            if (_library == null) return;
            path = path.Trim().Trim('"');
            _library.Log($"[Command] Обработка команды: {command}, путь: '{path}'");

            if (command == "MANAGE")
            {
                OpenFolderManageWindow(path);
            }
            else if (command == "TOGGLE-STYLE" || command == "TOGGLE_STYLE")
            {
                ToggleFolderStyle(path);
            }
            else if (command == "SETTINGS")
            {
                _trayManager?.OpenSettings();
            }
            else if (command == "IMPORT")
            {
                var parts = path.Split('|');
                if (parts.Length >= 2)
                {
                    string containerPath = parts[0].Trim().Trim('"');
                    var filesToImport = parts.Skip(1).Where(f => !string.IsNullOrWhiteSpace(f)).ToList();
                    ImportFilesIntoContainer(containerPath, filesToImport);
                }
            }
        }

        private void ImportFilesIntoContainer(string containerPath, List<string> files)
        {
            if (_library == null || !File.Exists(containerPath)) return;

            var desc = FolderDescriptor.EnsureInitialized(containerPath);
            var folder = _library.Database.GetFolderById(desc.FolderId);
            string folderName = folder?.DisplayName ?? Path.GetFileNameWithoutExtension(containerPath);

            var results = _library.Storage.ImportPaths(desc.FolderId, files, PromptExecutableAction);
            int successCount = results.Count(r => r.Success);

            if (successCount > 0)
            {
                // Update 4-thumbnail dynamic icon
                var dbItems = _library.Database.GetItemsByFolderId(desc.FolderId);
                var itemPaths = dbItems?.Select(i => _library.GetItemFullPath(i))
                    .Where(p => !string.IsNullOrEmpty(p) && (File.Exists(p) || Directory.Exists(p)))
                    .Take(4).ToList();

                var style = folder?.Style ?? FolderStyle.Custom;
                string cacheDir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "FastFolders", "Cache", "Icons");
                Directory.CreateDirectory(cacheDir);
                string icoPath = Path.Combine(cacheDir, $"{desc.FolderId}.ico");

                FastFolders.App.Icons.IconComposer.UpdateContainerIcon(style, icoPath, itemPaths, containerPath);

                _hoverManager?.RefreshOpenPanel(desc.FolderId);

                _trayManager?.ShowNotification(
                    $"Импортировано: {successCount} элемент(ов)",
                    $"Элементы добавлены в FastFolder \"{folderName}\"",
                    System.Windows.Forms.ToolTipIcon.Info);

                _hoverManager?.RefreshDesktopFolders();
            }
        }

        private void UpdateFolderIcon(string folderId, string? ffolderPath = null)
        {
            try
            {
                if (_library == null) return;
                var folder = _library.Database.GetFolderById(folderId);
                var style = folder?.Style ?? FolderStyle.Custom;

                if (string.IsNullOrEmpty(ffolderPath))
                {
                    string desktopDir = Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
                    string name = folder?.DisplayName ?? "FastFolder";
                    ffolderPath = Path.Combine(desktopDir, $"{name}.ffolder");
                }

                var dbItems = _library.Database.GetItemsByFolderId(folderId);
                var itemPaths = dbItems?.Select(i => _library.GetItemFullPath(i))
                    .Where(p => !string.IsNullOrEmpty(p) && (File.Exists(p) || Directory.Exists(p)))
                    .Take(4).ToList() ?? new List<string>();

                string cacheDir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "FastFolders", "Cache", "Icons");
                Directory.CreateDirectory(cacheDir);
                string icoPath = Path.Combine(cacheDir, $"{folderId}.ico");

                FastFolders.App.Icons.IconComposer.UpdateContainerIcon(style, icoPath, itemPaths, ffolderPath);
            }
            catch { }
        }

        private void InitializeAllDesktopFolderIcons()
        {
            try
            {
                string desktopDir = Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
                if (!Directory.Exists(desktopDir)) return;

                foreach (var file in Directory.GetFiles(desktopDir, "*.ffolder"))
                {
                    if (FolderDescriptor.TryRead(file, out var desc) && desc != null)
                    {
                        UpdateFolderIcon(desc.FolderId, file);
                    }
                }
            }
            catch { }
        }

        private bool PromptExecutableAction(string exePath)
        {
            string fileName = Path.GetFileName(exePath);
            var result = WpfMessageBox.Show(
                $"Вы переносите исполняемый файл \"{fileName}\".\n\n" +
                "Рекомендуется создать ярлык на программу, чтобы сохранить доступ к её файлам и библиотекам.\n\n" +
                "Создать ярлык в FastFolder (Да) или переместить файл целиком (Нет)?",
                "Импорт программы",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);

            return result == MessageBoxResult.Yes;
        }

        private void OpenFolderManageWindow(string filePath)
        {
            filePath = filePath.Trim().Trim('"');
            if (_library == null) return;

            if (!File.Exists(filePath))
            {
                _library.Log($"[FolderManageWindow] Файл не найден: '{filePath}'");
                return;
            }

            var window = new FolderManageWindow(filePath, _library);
            window.Topmost = true;
            window.Show();
            window.Topmost = false;
            window.Activate();
            window.Focus();
        }

        private void ToggleFolderStyle(string filePath)
        {
            filePath = filePath.Trim().Trim('"');
            if (_library == null) return;

            if (!File.Exists(filePath))
            {
                _library.Log($"[ToggleFolderStyle] Файл не найден: '{filePath}'");
                return;
            }

            var desc = FolderDescriptor.EnsureInitialized(filePath);
            var newStyle = _library.Database.ToggleFolderStyle(desc.FolderId);
            string name = Path.GetFileNameWithoutExtension(filePath);

            string cacheDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "FastFolders", "Cache", "Icons");
            Directory.CreateDirectory(cacheDir);
            string icoPath = Path.Combine(cacheDir, $"{desc.FolderId}.ico");

            var dbItems = _library.Database.GetItemsByFolderId(desc.FolderId);
            var itemPaths = dbItems?.Select(i => _library.GetItemFullPath(i)).Where(p => !string.IsNullOrEmpty(p) && (File.Exists(p) || Directory.Exists(p))).Take(4).ToList();
            FastFolders.App.Icons.IconComposer.UpdateContainerIcon(newStyle, icoPath, itemPaths, filePath, isStyleChange: false);

            _trayManager?.ShowNotification(
                $"Стиль изменен: {name}",
                $"Оформление переключено на: {(newStyle == FolderStyle.Custom ? "Custom Style (Темный)" : "Windows Style (Желтая папка)")}",
                System.Windows.Forms.ToolTipIcon.Info);
        }

        private void OnExitRequested()
        {
            Cleanup();
            Shutdown(0);
        }

        protected override void OnExit(ExitEventArgs e)
        {
            _library?.Log($"[App] Приложение завершается (ExitCode: {e.ApplicationExitCode})");
            Cleanup();
            base.OnExit(e);
        }

        private void Cleanup()
        {
            _hoverManager?.Dispose();
            _hoverManager = null;

            _desktopWatcher?.Dispose();
            _desktopWatcher = null;

            _ipcServer?.Dispose();
            _ipcServer = null;

            _trayManager?.Dispose();
            _trayManager = null;

            if (_singleInstanceMutex != null)
            {
                try { _singleInstanceMutex.ReleaseMutex(); } catch { }
                _singleInstanceMutex.Dispose();
                _singleInstanceMutex = null;
            }
        }

        private void SetupExceptionHandling()
        {
            DispatcherUnhandledException += (s, args) =>
            {
                LogError("DispatcherUnhandledException", args.Exception);
                WpfMessageBox.Show($"Ошибка приложения:\n{args.Exception.Message}", "FastFolders Error", MessageBoxButton.OK, MessageBoxImage.Error);
                args.Handled = true;
            };

            AppDomain.CurrentDomain.UnhandledException += (s, args) =>
            {
                if (args.ExceptionObject is Exception ex)
                {
                    LogError("UnhandledException", ex);
                    WpfMessageBox.Show($"Критическая ошибка:\n{ex.Message}", "FastFolders Fatal", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            };
        }

        private static void LogError(string source, Exception ex)
        {
            try
            {
                string logDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FastFolders", "Logs");
                Directory.CreateDirectory(logDir);
                string logFile = Path.Combine(logDir, "app_crash.log");
                File.AppendAllText(logFile, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] [{source}] {ex.Message}\r\n{ex.StackTrace}\r\n\r\n");
            }
            catch { }
        }
    }
}
