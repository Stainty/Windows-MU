using System.Windows;
using System.Windows.Threading;
using ClipboardVault.App.Services;
using ClipboardVault.App.Views;
using ClipboardVault.Infrastructure.Services;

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

        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;

        _bootstrapper = new AppBootstrapper(this);
        if (!_bootstrapper.Start())
        {
            Shutdown(0);
        }
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        SafeDiagnosticLogger.LogError("ui-dispatcher", e.Exception);
        e.Handled = true;
        AppMessageBox.Show(
            "Непредвиденная ошибка",
            "Произошла ошибка при выполнении операции. Подробности кода ошибки записаны в диагностический журнал без сохранения ваших данных.",
            AppMessageKind.Error,
            MainWindow);
    }

    private static void OnDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        if (e.ExceptionObject is Exception ex)
        {
            SafeDiagnosticLogger.LogError("appdomain", ex);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _bootstrapper?.Dispose();
        base.OnExit(e);
    }
}
