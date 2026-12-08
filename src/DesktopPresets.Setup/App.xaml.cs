using System.Windows;

namespace DesktopPresets.Setup;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var uninstallIndex = Array.FindIndex(e.Args, a => string.Equals(a, "--uninstall", StringComparison.OrdinalIgnoreCase));
        if (uninstallIndex >= 0)
        {
            var installDir = uninstallIndex + 1 < e.Args.Length ? e.Args[uninstallIndex + 1] : null;
            DesktopPresets.Setup.MainWindow.RunUninstall(installDir);
            Shutdown();
            return;
        }

        new DesktopPresets.Setup.MainWindow().Show();
    }
}
