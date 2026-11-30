using System.Windows;
using ClipboardVault.App.Services;

namespace ClipboardVault.App;

/// <summary>
/// Точка входа WPF-приложения.
/// </summary>
public partial class App : Application
{
    private AppBootstrapper? _bootstrapper;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _bootstrapper = new AppBootstrapper(this);
        if (!_bootstrapper.Start())
        {
            Shutdown(0);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _bootstrapper?.Dispose();
        base.OnExit(e);
    }
}
