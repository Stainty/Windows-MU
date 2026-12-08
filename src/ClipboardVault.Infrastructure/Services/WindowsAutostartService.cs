using System.Diagnostics;
using System.IO;
using System.Security;
using System.Security.Principal;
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

    public Task<AutostartMode> GetCurrentModeAsync(CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (IsTaskScheduledForCurrentExe())
            {
                return AutostartMode.TaskSchedulerFastStartup;
            }

            if (IsRegistryRunConfiguredForCurrentExe())
            {
                return AutostartMode.RegistryRun;
            }

            return AutostartMode.None;
        }, cancellationToken);
    }

    public Task SetModeAsync(AutostartMode mode, CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            switch (mode)
            {
                case AutostartMode.TaskSchedulerFastStartup:
                    CreateScheduledTask();
                    RemoveRegistryRun();
                    break;

                case AutostartMode.RegistryRun:
                    SetRegistryRun();
                    DeleteScheduledTaskBestEffort();
                    break;

                default:
                    RemoveRegistryRun();
                    DeleteScheduledTaskBestEffort();
                    break;
            }
        }, cancellationToken);
    }

    private static string GetExecutablePath()
    {
        return Environment.ProcessPath
            ?? throw new InvalidOperationException("Не удалось определить путь к исполняемому файлу приложения.");
    }

    private static bool IsTaskScheduledForCurrentExe()
    {
        try
        {
            var (exitCode, output) = RunSchtasksWithOutput($"/Query /TN \"{TaskName}\" /XML");
            if (exitCode != 0 || string.IsNullOrWhiteSpace(output))
            {
                return false;
            }

            string currentExe = GetExecutablePath();
            return output.Contains(currentExe, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex)
        {
            SafeDiagnosticLogger.LogError("autostart-query-task", ex);
            return false;
        }
    }

    private static void CreateScheduledTask()
    {
        string exePath = GetExecutablePath();
        string escapedExe = SecurityElement.Escape(exePath);
        string userSid = WindowsIdentity.GetCurrent().User?.Value ?? string.Empty;
        string userIdElement = !string.IsNullOrEmpty(userSid)
            ? $"<UserId>{SecurityElement.Escape(userSid)}</UserId>"
            : string.Empty;

        string xml = $"""
<?xml version="1.0" encoding="UTF-16"?>
<Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
  <Triggers>
    <LogonTrigger>
      <Enabled>true</Enabled>
      {userIdElement}
    </LogonTrigger>
  </Triggers>
  <Principals>
    <Principal id="Author">
      {userIdElement}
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
        var (queryCode, _) = RunSchtasksWithOutput($"/Query /TN \"{TaskName}\"");
        if (queryCode != 0)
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

    private static (int ExitCode, string Output) RunSchtasksWithOutput(string arguments)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo
            {
                FileName = "schtasks.exe",
                Arguments = arguments,
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            });

            if (process is null)
            {
                return (-1, string.Empty);
            }

            using var cts = new CancellationTokenSource(3000);
            try
            {
                Task<string> readTask = process.StandardOutput.ReadToEndAsync(cts.Token);
                Task waitTask = process.WaitForExitAsync(cts.Token);
                Task.WhenAll(readTask, waitTask).GetAwaiter().GetResult();
                return (process.ExitCode, readTask.Result);
            }
            catch (OperationCanceledException)
            {
                try { process.Kill(entireProcessTree: true); } catch { }
                return (-1, string.Empty);
            }
        }
        catch (Exception ex)
        {
            SafeDiagnosticLogger.LogError("schtasks-query", ex);
            return (-1, string.Empty);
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

            if (!process.WaitForExit(10000))
            {
                try { process.Kill(entireProcessTree: true); } catch { }
                return -1;
            }

            return process.ExitCode;
        }
        catch (Exception ex)
        {
            SafeDiagnosticLogger.LogError("schtasks-exec", ex);
            return -1;
        }
    }

    private static bool IsRegistryRunConfiguredForCurrentExe()
    {
        using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RegistryRunSubKey, writable: false);
        if (key?.GetValue(RegistryValueName) is not string value || string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        string currentExe = GetExecutablePath();
        return value.Contains(currentExe, StringComparison.OrdinalIgnoreCase);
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
