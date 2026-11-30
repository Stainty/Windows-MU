using System.Diagnostics;
using System.IO;
using System.Security;
using System.Text;
using ClipboardVault.Core.Services;
using Microsoft.Win32;

namespace ClipboardVault.Infrastructure.Services;

/// <summary>
/// Настройка автозапуска через Планировщик заданий Windows (быстрый старт) или реестр HKCU.
/// </summary>
public sealed class WindowsAutostartService : IAutostartService
{
    private const string TaskName = "ClipboardVault_FastStartup";
    private const string RegistryRunSubKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";
    private const string RegistryValueName = "ClipboardVault";

    public AutostartMode GetCurrentMode()
    {
        if (IsTaskScheduled())
        {
            return AutostartMode.TaskSchedulerFastStartup;
        }

        if (IsRegistryRunConfigured())
        {
            return AutostartMode.RegistryRun;
        }

        return AutostartMode.None;
    }

    public void SetMode(AutostartMode mode)
    {
        switch (mode)
        {
            case AutostartMode.TaskSchedulerFastStartup:
                RemoveRegistryRun();
                CreateScheduledTask();
                break;

            case AutostartMode.RegistryRun:
                DeleteScheduledTaskBestEffort();
                SetRegistryRun();
                break;

            default:
                RemoveRegistryRun();
                DeleteScheduledTaskBestEffort();
                break;
        }
    }

    private static string GetExecutablePath()
    {
        return Environment.ProcessPath
            ?? throw new InvalidOperationException("Не удалось определить путь к исполняемому файлу приложения.");
    }

    private static bool IsTaskScheduled()
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo
            {
                FileName = "schtasks.exe",
                Arguments = $"/Query /TN \"{TaskName}\"",
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            });

            if (process is null)
            {
                return false;
            }

            process.WaitForExit(3000);
            return process.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }

    private static void CreateScheduledTask()
    {
        string exePath = GetExecutablePath();
        string escapedExe = SecurityElement.Escape(exePath);
        string xml = $"""
<?xml version="1.0" encoding="UTF-16"?>
<Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
  <Triggers>
    <LogonTrigger>
      <Enabled>true</Enabled>
    </LogonTrigger>
  </Triggers>
  <Principals>
    <Principal id="Author">
      <LogonType>InteractiveToken</LogonType>
      <RunLevel>LeastPrivilege</RunLevel>
    </Principal>
  </Principals>
  <Settings>
    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
    <AllowHardTerminate>true</AllowHardTerminate>
    <StartWhenAvailable>true</StartWhenAvailable>
    <RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable>
    <AllowStartOnDemand>true</AllowStartOnDemand>
    <Enabled>true</Enabled>
    <Hidden>false</Hidden>
    <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
    <Priority>7</Priority>
  </Settings>
  <Actions Context="Author">
    <Exec>
      <Command>{escapedExe}</Command>
      <Arguments>--autostart</Arguments>
    </Exec>
  </Actions>
</Task>
""";

        string tempXmlPath = Path.Combine(Path.GetTempPath(), $"ClipboardVault_Task_{Guid.NewGuid():N}.xml");
        try
        {
            File.WriteAllText(tempXmlPath, xml, Encoding.Unicode);
            string args = $"/Create /TN \"{TaskName}\" /XML \"{tempXmlPath}\" /F";

            int exitCode = RunSchtasks(args, elevate: false);
            if (exitCode != 0)
            {
                exitCode = RunSchtasks(args, elevate: true);
                if (exitCode != 0)
                {
                    throw new InvalidOperationException("Не удалось создать задачу в Планировщике заданий Windows.");
                }
            }
        }
        finally
        {
            try
            {
                if (File.Exists(tempXmlPath))
                {
                    File.Delete(tempXmlPath);
                }
            }
            catch
            {
                // Best-effort cleanup
            }
        }
    }

    private static void DeleteScheduledTaskBestEffort()
    {
        if (!IsTaskScheduled())
        {
            return;
        }

        string args = $"/Delete /TN \"{TaskName}\" /F";
        int exitCode = RunSchtasks(args, elevate: false);
        if (exitCode != 0)
        {
            RunSchtasks(args, elevate: true);
        }
    }

    private static int RunSchtasks(string arguments, bool elevate)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "schtasks.exe",
                Arguments = arguments,
                CreateNoWindow = true,
                UseShellExecute = elevate
            };

            if (elevate)
            {
                psi.Verb = "runas";
                psi.WindowStyle = ProcessWindowStyle.Hidden;
            }
            else
            {
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
            }

            using Process? process = Process.Start(psi);
            if (process is null)
            {
                return -1;
            }

            process.WaitForExit(10000);
            return process.ExitCode;
        }
        catch
        {
            return -1;
        }
    }

    private static bool IsRegistryRunConfigured()
    {
        using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RegistryRunSubKey, writable: false);
        return key?.GetValue(RegistryValueName) is string value && !string.IsNullOrWhiteSpace(value);
    }

    private static void SetRegistryRun()
    {
        string exePath = GetExecutablePath();
        using RegistryKey key = Registry.CurrentUser.CreateSubKey(RegistryRunSubKey, writable: true);
        key.SetValue(RegistryValueName, $"\"{exePath}\" --autostart", RegistryValueKind.String);
    }

    private static void RemoveRegistryRun()
    {
        using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RegistryRunSubKey, writable: true);
        if (key?.GetValue(RegistryValueName) is not null)
        {
            key.DeleteValue(RegistryValueName, throwOnMissingValue: false);
        }
    }
}
