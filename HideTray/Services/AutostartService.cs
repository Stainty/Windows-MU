using System;
using System.Diagnostics;
using System.IO;
using System.Security;
using System.Security.Principal;
using System.Text;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace HideTray.Services
{
    public enum AutostartMode
    {
        None = 0,
        TaskScheduler = 1,
        Registry = 2
    }

    public class AutostartService
    {
        private const string RunKeyPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";
        private const string AppName = "HideTray";
        private const string TaskName = "HideTray_FastStartup";

        public Task<AutostartMode> GetCurrentModeAsync()
        {
            return Task.Run(GetCurrentMode);
        }

        public Task<bool> SetAutostartModeAsync(AutostartMode mode, string? customExePath = null)
        {
            return Task.Run(() => SetAutostartMode(mode, customExePath));
        }

        public AutostartMode GetCurrentMode()
        {
            if (IsTaskSchedulerEnabled())
            {
                return AutostartMode.TaskScheduler;
            }

            if (IsRegistryAutostartEnabled())
            {
                return AutostartMode.Registry;
            }

            return AutostartMode.None;
        }

        public bool IsTaskSchedulerEnabled()
        {
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = "schtasks.exe",
                    Arguments = $"/Query /TN \"{TaskName}\"",
                    CreateNoWindow = true,
                    UseShellExecute = false
                };

                using var proc = Process.Start(psi);
                if (proc == null) return false;
                if (!proc.WaitForExit(3000))
                {
                    try { proc.Kill(); } catch { }
                    return false;
                }
                return proc.ExitCode == 0;
            }
            catch
            {
                return false;
            }
        }

        public bool IsRegistryAutostartEnabled()
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, false);
                return key?.GetValue(AppName) != null;
            }
            catch
            {
                return false;
            }
        }

        public bool SetAutostartMode(AutostartMode mode, string? customExePath = null)
        {
            string? exePath = customExePath ?? GetExecutablePath();
            if (mode != AutostartMode.None && string.IsNullOrEmpty(exePath))
            {
                return false;
            }

            switch (mode)
            {
                case AutostartMode.TaskScheduler:
                    if (CreateScheduledTask(exePath!))
                    {
                        SetRegistryAutostart(false, null);
                        return true;
                    }
                    return false;

                case AutostartMode.Registry:
                    DeleteScheduledTask();
                    return SetRegistryAutostart(true, exePath);

                case AutostartMode.None:
                default:
                    DeleteScheduledTask();
                    SetRegistryAutostart(false, null);
                    return true;
            }
        }

        private static bool SetRegistryAutostart(bool enable, string? exePath)
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, true);
                if (key == null) return false;

                if (enable && !string.IsNullOrEmpty(exePath))
                {
                    key.SetValue(AppName, $"\"{exePath}\" --autostart");
                }
                else
                {
                    key.DeleteValue(AppName, false);
                }
                return true;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Failed to set registry autostart: {ex.Message}");
                return false;
            }
        }

        private static bool CreateScheduledTask(string exePath)
        {
            string tempXml = Path.Combine(Path.GetTempPath(), $"HideTray_Task_{Guid.NewGuid():N}.xml");
            try
            {
                string userId = WindowsIdentity.GetCurrent().Name;
                string exeDir = Path.GetDirectoryName(exePath) ?? "";

                string xml = $@"<?xml version=""1.0"" encoding=""UTF-16""?>
<Task version=""1.2"" xmlns=""http://schemas.microsoft.com/windows/2004/02/mit/task"">
  <RegistrationInfo>
    <Description>Fast startup for HideTray</Description>
  </RegistrationInfo>
  <Triggers>
    <LogonTrigger>
      <Enabled>true</Enabled>
      <UserId>{SecurityElement.Escape(userId)}</UserId>
    </LogonTrigger>
  </Triggers>
  <Principals>
    <Principal id=""Author"">
      <UserId>{SecurityElement.Escape(userId)}</UserId>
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
    <IdleSettings>
      <StopOnIdleEnd>false</StopOnIdleEnd>
      <RestartOnIdle>false</RestartOnIdle>
    </IdleSettings>
    <AllowStartOnDemand>true</AllowStartOnDemand>
    <Enabled>true</Enabled>
    <Hidden>false</Hidden>
    <RunOnlyIfIdle>false</RunOnlyIfIdle>
    <WakeToRun>false</WakeToRun>
    <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
    <Priority>7</Priority>
  </Settings>
  <Actions Context=""Author"">
    <Exec>
      <Command>{SecurityElement.Escape(exePath)}</Command>
      <Arguments>--autostart</Arguments>
      <WorkingDirectory>{SecurityElement.Escape(exeDir)}</WorkingDirectory>
    </Exec>
  </Actions>
</Task>";

                File.WriteAllText(tempXml, xml, Encoding.Unicode);

                if (RunSchtasks($"/Create /TN \"{TaskName}\" /XML \"{tempXml}\" /F", elevated: false))
                {
                    return true;
                }

                return RunSchtasks($"/Create /TN \"{TaskName}\" /XML \"{tempXml}\" /F", elevated: true);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Failed to create scheduled task: {ex.Message}");
                return false;
            }
            finally
            {
                try
                {
                    if (File.Exists(tempXml)) File.Delete(tempXml);
                }
                catch { }
            }
        }

        private void DeleteScheduledTask()
        {
            if (!IsTaskSchedulerEnabled()) return;

            if (!RunSchtasks($"/Delete /TN \"{TaskName}\" /F", elevated: false))
            {
                RunSchtasks($"/Delete /TN \"{TaskName}\" /F", elevated: true);
            }
        }

        private static bool RunSchtasks(string arguments, bool elevated)
        {
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = "schtasks.exe",
                    Arguments = arguments,
                    WindowStyle = ProcessWindowStyle.Hidden
                };

                if (elevated)
                {
                    psi.UseShellExecute = true;
                    psi.Verb = "runas";
                }
                else
                {
                    psi.UseShellExecute = false;
                    psi.CreateNoWindow = true;
                }

                using var proc = Process.Start(psi);
                if (proc == null) return false;
                if (!proc.WaitForExit(10000))
                {
                    try { proc.Kill(); } catch { }
                    return false;
                }
                return proc.ExitCode == 0;
            }
            catch
            {
                return false;
            }
        }

        private static string? GetExecutablePath()
        {
            string? exePath = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exePath))
            {
                using var proc = Process.GetCurrentProcess();
                exePath = proc.MainModule?.FileName;
            }
            return exePath;
        }
    }
}
