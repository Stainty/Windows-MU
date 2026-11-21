using System;
using System.IO;
using System.Windows;

namespace FastFolders.Prototype
{
    public partial class App : Application
    {
        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            DispatcherUnhandledException += (s, args) =>
            {
                LogError("DispatcherUnhandledException", args.Exception);
                MessageBox.Show($"Ошибка приложения:\n{args.Exception.Message}\n\nСтек:\n{args.Exception.StackTrace}", "FastFolders Error", MessageBoxButton.OK, MessageBoxImage.Error);
                args.Handled = true;
            };

            AppDomain.CurrentDomain.UnhandledException += (s, args) =>
            {
                if (args.ExceptionObject is Exception ex)
                {
                    LogError("UnhandledException", ex);
                    MessageBox.Show($"Критическая ошибка:\n{ex.Message}", "FastFolders Fatal", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            };
        }

        private static void LogError(string source, Exception ex)
        {
            try
            {
                string logDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FastFolders", "Logs");
                Directory.CreateDirectory(logDir);
                string logFile = Path.Combine(logDir, "prototype_crash.log");
                File.AppendAllText(logFile, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] [{source}] {ex.Message}\r\n{ex.StackTrace}\r\n\r\n");
            }
            catch { }
        }
    }
}
