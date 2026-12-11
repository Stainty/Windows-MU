using System.Windows;
using System.Windows.Media;
using HideTray.Services;
using HideTray.ViewModels;

namespace HideTray.Views
{
    public partial class SettingsWindow : Window
    {
        private readonly MainViewModel _viewModel;
        private bool _updatingUi = false;

        public SettingsWindow(MainViewModel viewModel)
        {
            InitializeComponent();
            _viewModel = viewModel;
            DataContext = viewModel;

            UpdateAutostartUi();
            Loaded += async (_, _) =>
            {
                await _viewModel.RefreshAutostartStatusAsync();
                UpdateAutostartUi();
            };
        }

        private void UpdateAutostartUi()
        {
            _updatingUi = true;
            try
            {
                var mode = _viewModel.CurrentAutostartMode;

                switch (mode)
                {
                    case AutostartMode.TaskScheduler:
                        AutostartBadge.Background = (System.Windows.Media.Brush)FindResource("ThemeStatusGreenBgBrush");
                        AutostartBadge.BorderBrush = (System.Windows.Media.Brush)FindResource("ThemeStatusGreenBrush");
                        AutostartBadgeText.Foreground = (System.Windows.Media.Brush)FindResource("ThemeStatusGreenBrush");
                        AutostartBadgeText.Text = "Планировщик (быстрый)";

                        BtnTaskScheduler.Content = "Отключить быстрый запуск (Планировщик)";
                        BtnTaskScheduler.Style = (Style)FindResource(typeof(System.Windows.Controls.Button));
                        ChkRegistryAutostart.IsChecked = false;
                        break;

                    case AutostartMode.Registry:
                        AutostartBadge.Background = (System.Windows.Media.Brush)FindResource("ThemeStatusBlueBgBrush");
                        AutostartBadge.BorderBrush = (System.Windows.Media.Brush)FindResource("ThemeStatusBlueBrush");
                        AutostartBadgeText.Foreground = (System.Windows.Media.Brush)FindResource("ThemeStatusBlueBrush");
                        AutostartBadgeText.Text = "Реестр Windows";

                        BtnTaskScheduler.Content = "Переключиться на быстрый запуск (Планировщик)";
                        BtnTaskScheduler.Style = (Style)FindResource("PrimaryButtonStyle");
                        ChkRegistryAutostart.IsChecked = true;
                        break;

                    default:
                        AutostartBadge.Background = (System.Windows.Media.Brush)FindResource("ThemeStatusNeutralBgBrush");
                        AutostartBadge.BorderBrush = (System.Windows.Media.Brush)FindResource("ThemeInnerPanelBorderBrush");
                        AutostartBadgeText.Foreground = (System.Windows.Media.Brush)FindResource("ThemeTextSecondaryBrush");
                        AutostartBadgeText.Text = "Отключён";

                        BtnTaskScheduler.Content = "Включить быстрый запуск (Планировщик заданий)";
                        BtnTaskScheduler.Style = (Style)FindResource("PrimaryButtonStyle");
                        ChkRegistryAutostart.IsChecked = false;
                        break;
                }
            }
            finally
            {
                _updatingUi = false;
            }
        }

        private async void BtnTaskScheduler_Click(object sender, RoutedEventArgs e)
        {
            if (_updatingUi) return;

            BtnTaskScheduler.IsEnabled = false;
            ChkRegistryAutostart.IsEnabled = false;
            try
            {
                var targetMode = _viewModel.CurrentAutostartMode == AutostartMode.TaskScheduler
                    ? AutostartMode.None
                    : AutostartMode.TaskScheduler;

                if (!await _viewModel.SetAutostartModeAsync(targetMode))
                {
                    AppMessageBox.ShowWarning(
                        "Не удалось изменить задачу в Планировщике заданий. Возможно, запрос прав администратора был отменён.",
                        "Автозапуск",
                        this
                    );
                }
            }
            finally
            {
                BtnTaskScheduler.IsEnabled = true;
                ChkRegistryAutostart.IsEnabled = true;
                UpdateAutostartUi();
            }
        }

        private async void ChkRegistryAutostart_Click(object sender, RoutedEventArgs e)
        {
            if (_updatingUi) return;

            BtnTaskScheduler.IsEnabled = false;
            ChkRegistryAutostart.IsEnabled = false;
            try
            {
                bool enable = ChkRegistryAutostart.IsChecked == true;
                var targetMode = enable ? AutostartMode.Registry : AutostartMode.None;

                if (!await _viewModel.SetAutostartModeAsync(targetMode))
                {
                    AppMessageBox.ShowWarning(
                        "Не удалось обновить запись автозапуска в реестре Windows.",
                        "Автозапуск",
                        this
                    );
                }
            }
            finally
            {
                BtnTaskScheduler.IsEnabled = true;
                ChkRegistryAutostart.IsEnabled = true;
                UpdateAutostartUi();
            }
        }

        private void BtnRestoreAll_Click(object sender, RoutedEventArgs e)
        {
            _viewModel.RestoreAllIconsEmergency();
            AppMessageBox.ShowInfo("Все сторонние значки трея восстановлены.", "HideTray", this);
        }

        private void BtnClose_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }
    }
}
