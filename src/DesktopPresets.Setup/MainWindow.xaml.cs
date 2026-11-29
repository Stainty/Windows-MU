using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security;
using System.Text;
using System.Windows;
using Microsoft.Win32;

namespace DesktopPresets.Setup;

public partial class MainWindow : Window
{
    private const string RunKeyPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValueName = "DesktopPresets";
    private const string FastTaskName = "DesktopPresets_FastStartup";

    public MainWindow()
    {
        InitializeComponent();
        InstallPathTextBox.Text = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Programs",
            "DesktopPresets");
    }

    private void OnBrowseFolderClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog
        {
            Title = "Выберите папку установки Desktop Presets"
        };

        if (dialog.ShowDialog(this) == true)
        {
            InstallPathTextBox.Text = dialog.FolderName;
        }
    }

    private async void OnInstallClick(object sender, RoutedEventArgs e)
    {
        var targetDir = InstallPathTextBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(targetDir))
        {
            MessageBox.Show("Укажите папку установки.", Title, MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (Process.GetProcessesByName("DesktopPresets").Length > 0)
        {
            MessageBox.Show(
                "Desktop Presets сейчас запущен. Закройте его через меню трея («Выход») и повторите установку.",
                Title,
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }

        InstallButton.IsEnabled = false;
        StatusTextBlock.Text = "Распаковка файлов…";

        var useFastTask = FastStartupRadio.IsChecked == true;
        var useRegistry = RegistryStartupRadio.IsChecked == true;
        var createShortcut = DesktopShortcutCheckBox.IsChecked == true;
        var launchAfter = LaunchAfterInstallCheckBox.IsChecked == true;

        try
        {
            var exePath = Path.Combine(targetDir, "DesktopPresets.exe");
            await Task.Run(() => ExtractPayload(targetDir));

            StatusTextBlock.Text = "Настройка автозапуска…";
            var startupWarning = await Task.Run(() => ConfigureStartup(exePath, useFastTask, useRegistry));

            if (createShortcut)
            {
                StatusTextBlock.Text = "Создание ярлыка…";
                CreateDesktopShortcut(exePath);
            }

            StatusTextBlock.Text = "Установка завершена.";

            if (!string.IsNullOrWhiteSpace(startupWarning))
            {
                MessageBox.Show(
                    $"Файлы установлены в:\n{targetDir}\n\nПримечание по автозапуску:\n{startupWarning}",
                    "Установка завершена",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }
            else
            {
                MessageBox.Show(
                    $"Desktop Presets успешно установлен в:\n{targetDir}",
                    "Установка завершена",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }

            if (launchAfter && File.Exists(exePath))
            {
                Process.Start(new ProcessStartInfo(exePath) { UseShellExecute = true });
            }

            Close();
        }
        catch (Exception ex)
        {
            StatusTextBlock.Text = "Ошибка установки.";
            MessageBox.Show($"Ошибка при установке: {ex.Message}", Title, MessageBoxButton.OK, MessageBoxImage.Error);
            InstallButton.IsEnabled = true;
        }
    }

    private static void ExtractPayload(string targetDir)
    {
        var assembly = Assembly.GetExecutingAssembly();
        var resourceName = assembly.GetManifestResourceNames()
            .FirstOrDefault(n => n.EndsWith("app-payload.zip", StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException("Встроенный архив приложения (app-payload.zip) не найден.");

        Directory.CreateDirectory(targetDir);

        using var stream = assembly.GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException("Не удалось открыть поток встроенного архива.");
        using var archive = new ZipArchive(stream, ZipArchiveMode.Read);
        archive.ExtractToDirectory(targetDir, overwriteFiles: true);
    }

    private static string? ConfigureStartup(string exePath, bool useFastTask, bool useRegistry)
    {
        if (useFastTask)
        {
            SetRegistryRun(enabled: false, exePath);
            return CreateFastStartupTask(exePath);
        }

        if (useRegistry)
        {
            DeleteFastStartupTaskIfExists();
            SetRegistryRun(enabled: true, exePath);
            return null;
        }

        DeleteFastStartupTaskIfExists();
        SetRegistryRun(enabled: false, exePath);
        return null;
    }

    private static void SetRegistryRun(bool enabled, string exePath)
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true)
            ?? Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true);

        if (enabled)
        {
            key.SetValue(RunValueName, $"\"{exePath}\" --autostart", RegistryValueKind.String);
        }
        else
        {
            key.DeleteValue(RunValueName, throwOnMissingValue: false);
        }
    }

    private static string? CreateFastStartupTask(string exePath)
    {
        var userId = $"{Environment.UserDomainName}\\{Environment.UserName}";
        var escapedUser = SecurityElement.Escape(userId);
        var escapedExe = SecurityElement.Escape(exePath);

        var xml = $"""
            <?xml version="1.0" encoding="UTF-16"?>
            <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
              <RegistrationInfo>
                <Description>Быстрый запуск Desktop Presets при входе пользователя в Windows</Description>
              </RegistrationInfo>
              <Triggers>
                <LogonTrigger>
                  <Enabled>true</Enabled>
                  <UserId>{escapedUser}</UserId>
                </LogonTrigger>
              </Triggers>
              <Principals>
                <Principal id="Author">
                  <UserId>{escapedUser}</UserId>
                  <LogonType>InteractiveToken</LogonType>
                  <RunLevel>LeastPrivilege</RunLevel>
                </Principal>
              </Principals>
              <Settings>
                <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
                <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
                <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
                <AllowHardTerminate>false</AllowHardTerminate>
                <StartWhenAvailable>true</StartWhenAvailable>
                <RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable>
                <AllowStartOnDemand>true</AllowStartOnDemand>
                <Enabled>true</Enabled>
                <Hidden>false</Hidden>
                <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
              </Settings>
              <Actions Context="Author">
                <Exec>
                  <Command>{escapedExe}</Command>
                  <Arguments>--autostart</Arguments>
                </Exec>
              </Actions>
            </Task>
            """;

        var tempXml = Path.Combine(Path.GetTempPath(), $"DesktopPresets_Task_{Guid.NewGuid():N}.xml");
        try
        {
            File.WriteAllText(tempXml, xml, Encoding.Unicode);
            var args = $"/Create /TN \"{FastTaskName}\" /XML \"{tempXml}\" /F";
            var (ok, cancelled, error) = RunSchtasks(args, allowElevation: true);
            if (!ok)
            {
                return cancelled
                    ? "Создание задачи быстрого запуска отменено пользователем. Вы можете включить её позже в «Настройках»."
                    : $"Не удалось создать задачу в Планировщике заданий ({error}). Вы можете включить её позже в «Настройках».";
            }

            return null;
        }
        finally
        {
            try { if (File.Exists(tempXml)) File.Delete(tempXml); } catch { }
        }
    }

    private static void DeleteFastStartupTaskIfExists()
    {
        var query = Process.Start(new ProcessStartInfo
        {
            FileName = "schtasks.exe",
            Arguments = $"/Query /TN \"{FastTaskName}\"",
            UseShellExecute = false,
            CreateNoWindow = true
        });
        query?.WaitForExit(3000);
        if (query is { ExitCode: 0 })
        {
            RunSchtasks($"/Delete /TN \"{FastTaskName}\" /F", allowElevation: true);
        }
    }

    private static (bool Success, bool Cancelled, string? Error) RunSchtasks(string arguments, bool allowElevation)
    {
        try
        {
            using var direct = Process.Start(new ProcessStartInfo
            {
                FileName = "schtasks.exe",
                Arguments = arguments,
                UseShellExecute = false,
                CreateNoWindow = true
            });
            if (direct is not null)
            {
                direct.WaitForExit(5000);
                if (direct.ExitCode == 0)
                {
                    return (true, false, null);
                }
            }
        }
        catch
        {
        }

        if (!allowElevation)
        {
            return (false, false, "Отказано в доступе");
        }

        try
        {
            using var elevated = Process.Start(new ProcessStartInfo
            {
                FileName = "schtasks.exe",
                Arguments = arguments,
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden
            });
            if (elevated is null)
            {
                return (false, false, "Не удалось запустить schtasks.exe");
            }

            elevated.WaitForExit(10000);
            return elevated.ExitCode == 0
                ? (true, false, null)
                : (false, false, $"Код {elevated.ExitCode}");
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            return (false, true, null);
        }
        catch (Exception ex)
        {
            return (false, false, ex.Message);
        }
    }

    private static void CreateDesktopShortcut(string exePath)
    {
        object? shell = null;
        object? shortcut = null;
        try
        {
            var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            var lnkPath = Path.Combine(desktop, "Desktop Presets.lnk");

            var shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType is null)
            {
                return;
            }

            shell = Activator.CreateInstance(shellType);
            if (shell is null)
            {
                return;
            }

            dynamic dynShell = shell;
            shortcut = dynShell.CreateShortcut(lnkPath);
            if (shortcut is not null)
            {
                dynamic sc = shortcut;
                sc.TargetPath = exePath;
                sc.WorkingDirectory = Path.GetDirectoryName(exePath) ?? string.Empty;
                sc.IconLocation = exePath;
                sc.Description = "Desktop Presets";
                sc.Save();
            }
        }
        catch
        {
        }
        finally
        {
            if (shortcut is not null && Marshal.IsComObject(shortcut)) Marshal.ReleaseComObject(shortcut);
            if (shell is not null && Marshal.IsComObject(shell)) Marshal.ReleaseComObject(shell);
        }
    }

    private void OnCloseClick(object sender, RoutedEventArgs e)
    {
        Close();
    }
}
