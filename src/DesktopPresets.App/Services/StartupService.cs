using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Security;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32;

namespace DesktopPresets.App.Services;

/// <summary>
/// Управление автозапуском приложения вместе с Windows через HKCU\...\Run или Планировщик заданий (быстрый запуск).
/// </summary>
public sealed class StartupService
{
    private const string RunKeyPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "DesktopPresets";
    private const string FastTaskName = "DesktopPresets_FastStartup";

    public bool IsEnabledInRegistry()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
        return key?.GetValue(ValueName) is string value && !string.IsNullOrWhiteSpace(value);
    }

    public void SetEnabled(bool enabled)
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true)
            ?? Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true);

        if (enabled)
        {
            var exePath = Environment.ProcessPath
                ?? throw new InvalidOperationException("Не удалось определить путь к исполняемому файлу.");
            key.SetValue(ValueName, $"\"{exePath}\" --autostart", RegistryValueKind.String);
        }
        else
        {
            key.DeleteValue(ValueName, throwOnMissingValue: false);
        }
    }

    public bool IsFastStartupTaskEnabled()
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "schtasks.exe",
                Arguments = $"/Query /TN \"{FastTaskName}\"",
                UseShellExecute = false,
                CreateNoWindow = true
            };

            using var process = Process.Start(psi);
            if (process is null)
            {
                return false;
            }

            if (!process.WaitForExit(3000))
            {
                try { process.Kill(); } catch { }
                return false;
            }

            return process.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }

    public (bool Success, string Message) EnableFastStartupTask()
    {
        var exePath = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exePath))
        {
            return (false, "Не удалось определить путь к исполняемому файлу.");
        }

        var userSid = WindowsIdentity.GetCurrent().User?.Value
            ?? $"{Environment.UserDomainName}\\{Environment.UserName}";
        var escapedUser = SecurityElement.Escape(userSid);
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

            var (ok, cancelled, error) = RunSchtasksWithOptionalElevation(args);
            if (!ok)
            {
                return cancelled
                    ? (false, "Создание задачи отменено пользователем.")
                    : (false, error ?? "Не удалось создать задачу в Планировщике заданий.");
            }

            SetEnabled(false);
            LoggingService.Info("Создана задача быстрого запуска в Планировщике заданий Windows.");
            return (true, "Задача быстрого запуска создана в Планировщике заданий. Обычный автозапуск через реестр отключён во избежание дублирования.");
        }
        finally
        {
            try
            {
                if (File.Exists(tempXml))
                {
                    File.Delete(tempXml);
                }
            }
            catch
            {
            }
        }
    }

    public (bool Success, string Message) DisableFastStartupTask()
    {
        var args = $"/Delete /TN \"{FastTaskName}\" /F";
        var (ok, cancelled, error) = RunSchtasksWithOptionalElevation(args);
        if (!ok)
        {
            return cancelled
                ? (false, "Удаление задачи отменено пользователем.")
                : (false, error ?? "Не удалось удалить задачу из Планировщика заданий.");
        }

        LoggingService.Info("Удалена задача быстрого запуска из Планировщика заданий Windows.");
        return (true, "Задача быстрого запуска удалена из Планировщика заданий.");
    }

    private static (bool Success, bool Cancelled, string? Error) RunSchtasksWithOptionalElevation(string arguments)
    {
        try
        {
            var directPsi = new ProcessStartInfo
            {
                FileName = "schtasks.exe",
                Arguments = arguments,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            using var directProc = Process.Start(directPsi);
            if (directProc is not null)
            {
                if (!directProc.WaitForExit(5000))
                {
                    try { directProc.Kill(); } catch { }
                }
                else if (directProc.ExitCode == 0)
                {
                    return (true, false, null);
                }
            }
        }
        catch
        {
        }

        try
        {
            var elevatedPsi = new ProcessStartInfo
            {
                FileName = "schtasks.exe",
                Arguments = arguments,
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden
            };

            using var elevatedProc = Process.Start(elevatedPsi);
            if (elevatedProc is null)
            {
                return (false, false, "Не удалось запустить schtasks.exe.");
            }

            if (!elevatedProc.WaitForExit(15000))
            {
                try { elevatedProc.Kill(); } catch { }
                return (false, false, "Превышено время ожидания schtasks.exe.");
            }

            return elevatedProc.ExitCode == 0
                ? (true, false, null)
                : (false, false, $"schtasks.exe завершился с кодом {elevatedProc.ExitCode}.");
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
}
