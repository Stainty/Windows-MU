using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using FastFolders.Core.Lifecycle;
using FastFolders.Core.Models;
using FastFolders.Core.Storage;
using WpfMessageBox = System.Windows.MessageBox;

namespace FastFolders.App.Views
{
    public partial class FolderManageWindow : Window
    {
        private string _filePath;
        private readonly LibraryManager _library;
        private FolderModel? _folder;
        private bool _isUpdatingUi = false;

        [DllImport("shell32.dll", CharSet = CharSet.Auto)]
        static extern int SHFileOperation(ref SHFILEOPSTRUCT FileOp);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        struct SHFILEOPSTRUCT
        {
            public IntPtr hwnd;
            [MarshalAs(UnmanagedType.U4)]
            public int wFunc;
            public string pFrom;
            public string? pTo;
            public short fFlags;
            [MarshalAs(UnmanagedType.Bool)]
            public bool fAnyOperationsAborted;
            public IntPtr hNameMappings;
            public string? lpszProgressTitle;
        }

        const int FO_DELETE = 0x0003;
        const short FOF_ALLOWUNDO = 0x0040;
        const short FOF_NOCONFIRMATION = 0x0010;

        public FolderManageWindow(string filePath, LibraryManager library)
        {
            InitializeComponent();
            _filePath = filePath;
            _library = library;

            LoadFolderData();
        }

        private void LoadFolderData()
        {
            if (!File.Exists(_filePath))
            {
                WpfMessageBox.Show($"Файл не найден:\n{_filePath}", "Ошибка", MessageBoxButton.OK, MessageBoxImage.Error);
                Close();
                return;
            }

            var descriptor = FolderDescriptor.EnsureInitialized(_filePath);
            _folder = _library.Database.GetFolderById(descriptor.FolderId);

            string fileName = Path.GetFileNameWithoutExtension(_filePath);
            if (_folder == null)
            {
                _folder = new FolderModel
                {
                    Id = descriptor.FolderId,
                    DisplayName = fileName,
                    Style = FolderStyle.Windows,
                    CreatedAt = DateTime.UtcNow
                };
                _library.Database.UpsertFolder(_folder);
            }

            _isUpdatingUi = true;
            try
            {
                TxtTitle.Text = $"FastFolder: {_folder.DisplayName}";
                TxtGuid.Text = $"GUID: {_folder.Id}";
                TxtFolderName.Text = _folder.DisplayName;

                if (_folder.Style == FolderStyle.Custom)
                {
                    RbCustomStyle.IsChecked = true;
                }
                else
                {
                    RbWindowsStyle.IsChecked = true;
                }

                // Load items
                var items = _library.Database.GetItemsByFolderId(_folder.Id);
                ListItems.ItemsSource = items;
                TxtEmptyHint.Visibility = (items == null || items.Count == 0) ? Visibility.Visible : Visibility.Collapsed;
            }
            finally
            {
                _isUpdatingUi = false;
            }
        }

        private void BtnRename_Click(object sender, RoutedEventArgs e)
        {
            string newName = TxtFolderName.Text.Trim();
            if (string.IsNullOrWhiteSpace(newName) || _folder == null) return;

            string dir = Path.GetDirectoryName(_filePath)!;
            string newPath = Path.Combine(dir, $"{newName}.ffolder");

            if (string.Equals(_filePath, newPath, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            if (File.Exists(newPath))
            {
                WpfMessageBox.Show("Файл с таким именем уже существует на рабочем столе.", "Внимание", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            try
            {
                File.Move(_filePath, newPath);
                _filePath = newPath;

                _folder.DisplayName = newName;
                _library.Database.UpdateFolderDisplayName(_folder.Id, newName);

                TxtTitle.Text = $"FastFolder: {newName}";
                WpfMessageBox.Show($"FastFolder успешно переименован в \"{newName}\"!", "Переименование", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                WpfMessageBox.Show($"Не удалось переименовать файл:\n{ex.Message}", "Ошибка", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void RbStyle_Checked(object sender, RoutedEventArgs e)
        {
            if (_isUpdatingUi || _folder == null) return;

            var newStyle = RbCustomStyle.IsChecked == true ? FolderStyle.Custom : FolderStyle.Windows;
            if (_folder.Style != newStyle)
            {
                _folder.Style = newStyle;
                _library.Database.UpdateFolderStyle(_folder.Id, newStyle);
                _library.Log($"[FolderManageWindow] Стиль оформления для \"{_folder.DisplayName}\" изменен на: {newStyle}");

                string cacheDir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "FastFolders", "Cache", "Icons");
                Directory.CreateDirectory(cacheDir);
                string icoPath = Path.Combine(cacheDir, $"container_{newStyle.ToString().ToLower()}.ico");

                var dbItems = _library.Database.GetItemsByFolderId(_folder.Id);
                var itemPaths = dbItems?.Select(i => _library.GetItemFullPath(i)).Where(p => !string.IsNullOrEmpty(p)).Take(4).ToList();
                FastFolders.App.Icons.IconComposer.UpdateContainerIcon(newStyle, icoPath, itemPaths, _filePath);
            }
        }

        private void BtnDeleteFolder_Click(object sender, RoutedEventArgs e)
        {
            if (_folder == null) return;

            var result = WpfMessageBox.Show(
                $"Вы уверены, что хотите удалить FastFolder \"{_folder.DisplayName}\"?\n\n" +
                $"Объект будет перемещен в Корзину Windows.\n" +
                $"Все файлы останутся сохранены в вашей библиотеке FastFolders.",
                "Подтверждение удаления",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);

            if (result == MessageBoxResult.Yes)
            {
                try
                {
                    // Move to Recycle Bin via SHFileOperation
                    SendToRecycleBin(_filePath);

                    // Detach items in DB and delete folder entry
                    _library.Database.DeleteFolder(_folder.Id);
                    _library.Log($"[FolderManageWindow] Удален контейнер \"{_folder.DisplayName}\" ({_folder.Id}). Файлы сохранены в библиотеке.");

                    Close();
                }
                catch (Exception ex)
                {
                    WpfMessageBox.Show($"Ошибка удаления:\n{ex.Message}", "Ошибка", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }

        private static void SendToRecycleBin(string path)
        {
            if (!File.Exists(path) && !Directory.Exists(path)) return;

            var shf = new SHFILEOPSTRUCT
            {
                wFunc = FO_DELETE,
                pFrom = path + '\0' + '\0',
                fFlags = FOF_ALLOWUNDO | FOF_NOCONFIRMATION
            };
            int res = SHFileOperation(ref shf);
            if (res != 0)
            {
                throw new InvalidOperationException($"SHFileOperation failed with code {res}");
            }
        }

        private void BtnClose_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }

        private void BtnAddFiles_Click(object sender, RoutedEventArgs e)
        {
            if (_folder == null) return;

            var ofd = new Microsoft.Win32.OpenFileDialog
            {
                Multiselect = true,
                Title = "Выберите файлы для добавления в FastFolder"
            };

            if (ofd.ShowDialog() == true && ofd.FileNames.Length > 0)
            {
                _library.Storage.ImportPaths(_folder.Id, ofd.FileNames);
                RefreshItemsList();
                UpdateDynamicIcon();
            }
        }

        private void BtnDeleteItem_Click(object sender, RoutedEventArgs e)
        {
            if (_folder == null || ListItems.SelectedItem is not ItemModel selectedItem) return;

            var res = WpfMessageBox.Show(
                $"Удалить элемент \"{selectedItem.DisplayName}\" из FastFolder?\n\nФайл будет перемещен в Корзину Windows.",
                "Подтверждение удаления",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);

            if (res == MessageBoxResult.Yes)
            {
                string targetPath = _library.GetItemFullPath(selectedItem);
                if (File.Exists(targetPath) || Directory.Exists(targetPath))
                {
                    try
                    {
                        SendToRecycleBin(targetPath);
                    }
                    catch { }
                }

                _library.Database.DeleteItem(selectedItem.Id);
                _library.Log($"[FolderManageWindow] Удален элемент '{selectedItem.DisplayName}' из '{_folder.DisplayName}'");
                RefreshItemsList();
                UpdateDynamicIcon();
            }
        }

        private void RefreshItemsList()
        {
            if (_folder == null) return;
            var items = _library.Database.GetItemsByFolderId(_folder.Id);
            ListItems.ItemsSource = items;
            TxtEmptyHint.Visibility = (items == null || items.Count == 0) ? Visibility.Visible : Visibility.Collapsed;
        }

        private void UpdateDynamicIcon()
        {
            if (_folder == null) return;
            var dbItems = _library.Database.GetItemsByFolderId(_folder.Id);
            var itemPaths = dbItems?.Select(i => _library.GetItemFullPath(i)).Where(p => !string.IsNullOrEmpty(p)).Take(4).ToList();

            string cacheDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "FastFolders", "Cache", "Icons");
            Directory.CreateDirectory(cacheDir);
            string icoPath = Path.Combine(cacheDir, $"container_{_folder.Style.ToString().ToLower()}.ico");

            FastFolders.App.Icons.IconComposer.UpdateContainerIcon(_folder.Style, icoPath, itemPaths, _filePath);
        }
    }
}
