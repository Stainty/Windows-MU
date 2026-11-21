using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;

namespace FastFolders.Prototype
{
    public partial class MainWindow : Window
    {
        [DllImport("user32.dll")]
        static extern bool GetCursorPos(out POINT lpPoint);

        [StructLayout(LayoutKind.Sequential)]
        public struct POINT { public int x; public int y; }

        private readonly HoverPanelWindow _hoverPanel = new HoverPanelWindow();
        private readonly DispatcherTimer _timer = new DispatcherTimer();
        private List<DesktopItemInfo> _desktopFastFolders = new List<DesktopItemInfo>();

        private DesktopItemInfo? _hoveredItem = null;
        private DateTime _hoverStartTime = DateTime.MinValue;
        private bool _isPanelShown = false;
        private int _ticksSinceRefresh = 0;

        public MainWindow()
        {
            InitializeComponent();
            RefreshDesktopFolders();
            GeneratePreviewIcon();

            _timer.Interval = TimeSpan.FromMilliseconds(40);
            _timer.Tick += Timer_Tick;
            _timer.Start();

            this.Closed += MainWindow_Closed;
        }

        private void MainWindow_Closed(object? sender, EventArgs e)
        {
            _timer.Stop();
            _hoverPanel.Close();
        }

        private void RefreshDesktopFolders()
        {
            try
            {
                var allItems = DesktopHelper.GetFastFoldersOnDesktop();
                // Filter only FastFolders: items ending with .ffolder or containing FastFolder
                _desktopFastFolders = allItems
                    .Where(i => i.Name.EndsWith(".ffolder", StringComparison.OrdinalIgnoreCase) ||
                                i.Name.Contains("FastFolder", StringComparison.OrdinalIgnoreCase))
                    .ToList();

                ListFastFolders.ItemsSource = _desktopFastFolders;
            }
            catch (Exception ex)
            {
                TxtHoverStatus.Text = $"Ошибка сканирования: {ex.Message}";
            }
        }

        private void Timer_Tick(object? sender, EventArgs e)
        {
            if (ChkActive.IsChecked != true) return;

            GetCursorPos(out POINT pt);
            TxtCursorPos.Text = $"X: {pt.x}, Y: {pt.y}";

            // Auto-refresh coordinates every 3 seconds (75 ticks * 40ms) in case icon moved
            _ticksSinceRefresh++;
            if (_ticksSinceRefresh >= 75 && !_isPanelShown)
            {
                _ticksSinceRefresh = 0;
                RefreshDesktopFolders();
            GeneratePreviewIcon();
            }

            if (_isPanelShown)
            {
                // Check if cursor left the union area
                if (!_hoverPanel.IsCursorInsideUnion(pt.x, pt.y))
                {
                    _hoverPanel.Hide();
                    _isPanelShown = false;
                    _hoveredItem = null;
                    _hoverStartTime = DateTime.MinValue;
                    TxtPanelStatus.Text = "Закрыта (мгновенно)";
                    TxtHoverStatus.Text = "Курсор вне зоны";
                }
                else
                {
                    TxtPanelStatus.Text = "Открыта";
                    TxtHoverStatus.Text = "Внутри зоны (значок + панель)";
                }
                return;
            }

            // Panel is not shown, check if hovering over any FastFolder
            DesktopItemInfo? matched = null;
            foreach (var folder in _desktopFastFolders)
            {
                if (folder.Contains(pt.x, pt.y))
                {
                    matched = folder;
                    break;
                }
            }

            if (matched.HasValue)
            {
                if (_hoveredItem?.Name != matched.Value.Name)
                {
                    _hoveredItem = matched.Value;
                    _hoverStartTime = DateTime.UtcNow;
                    TxtHoverStatus.Text = $"Наведение на \"{_hoveredItem.Value.Name}\"...";
                }
                else
                {
                    // Check if hovered for ~300ms
                    double elapsedMs = (DateTime.UtcNow - _hoverStartTime).TotalMilliseconds;
                    TxtHoverStatus.Text = $"Наведение: {(int)elapsedMs} / 300 мс";

                    if (elapsedMs >= 300)
                    {
                        _hoverPanel.PositionNear(matched.Value);
                        _hoverPanel.Show();
                        _isPanelShown = true;
                        TxtPanelStatus.Text = "Открыта";
                    }
                }
            }
            else
            {
                _hoveredItem = null;
                _hoverStartTime = DateTime.MinValue;
                TxtHoverStatus.Text = "Вне значка";
            }
        }

        private void BtnCreateTestFolder_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                string desktopPath = Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
                string newFolderFile = Path.Combine(desktopPath, "Моя FastFolder.ffolder");
                int counter = 1;
                while (File.Exists(newFolderFile))
                {
                    newFolderFile = Path.Combine(desktopPath, $"Моя FastFolder ({counter}).ffolder");
                    counter++;
                }

                string jsonContent = $"{{\"schemaVersion\":1,\"folderId\":\"{Guid.NewGuid()}\"}}";
                File.WriteAllText(newFolderFile, jsonContent);

                RefreshDesktopFolders();
            GeneratePreviewIcon();
                MessageBox.Show($"Файл создан на рабочем столе:\n{Path.GetFileName(newFolderFile)}\n\nТеперь он появится в списке и будет реагировать на наведение!", "FastFolders Prototype", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Ошибка создания: {ex.Message}", "Ошибка", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void BtnRefresh_Click(object sender, RoutedEventArgs e)
        {
            RefreshDesktopFolders();
            GeneratePreviewIcon();
        }

        private void GeneratePreviewIcon()
        {
            try
            {
                var files = new List<string>
                {
                    Path.Combine(Environment.SystemDirectory, "notepad.exe"),
                    Path.Combine(Environment.SystemDirectory, "calc.exe"),
                    Path.Combine(Environment.SystemDirectory, "cmd.exe"),
                    Path.Combine(Environment.SystemDirectory, "mspaint.exe")
                };

                var bmp = IconComposer.CreateFourThumbnailsIcon(files, 256);
                ImgFourThumbnails.Source = bmp;

                string cacheDir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "FastFolders", "Cache", "Icons");
                if (!Directory.Exists(cacheDir)) Directory.CreateDirectory(cacheDir);

                string outIco = Path.Combine(cacheDir, "test_preview.ico");
                IconComposer.SaveBitmapSourceAsIco(bmp, outIco);
            }
            catch (Exception ex)
            {
                TxtHoverStatus.Text = $"Ошибка генерации иконки: {ex.Message}";
            }
        }

        private void BtnGenerateIcon_Click(object sender, RoutedEventArgs e)
        {
            GeneratePreviewIcon();
            MessageBox.Show("Иконка из 4 системных миниатюр успешно сгенерирована и сохранена в кэш!", "FastFolders Prototype", MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }
}
