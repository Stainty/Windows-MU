using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using FastFolders.Core.Lifecycle;
using FastFolders.Core.Models;
using FastFolders.Core.Storage;

namespace FastFolders.App.Views
{
    public class ManageItemViewModel
    {
        public ItemModel Model { get; set; } = new();
        public string DisplayName => Model.DisplayName;
        public string KindDisplay => Model.Kind switch
        {
            ItemKind.StoredFile => Model.IsMissing ? "Файл (недоступен)" : "Файл",
            ItemKind.StoredDirectory => Model.IsMissing ? "Папка (недоступна)" : "Папка",
            ItemKind.Shortcut => Model.IsMissing ? "Ярлык (недоступен)" : "Ярлык",
            _ => Model.Kind.ToString()
        };
    }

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

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern void SHChangeNotify(int wEventId, uint uFlags, string? dwItem1, string? dwItem2);

        public FolderManageWindow(string filePath, LibraryManager library)
        {
            InitializeComponent();
            SourceInitialized += (s, e) => EnableDarkFrame();
            _filePath = filePath;
            _library = library;

            LoadFolderData();
        }

        private void EnableDarkFrame()
        {
            try
            {
                IntPtr hwnd = new WindowInteropHelper(this).Handle;
                int dark = 1;
                DwmSetWindowAttribute(hwnd, 20, ref dark, sizeof(int));
                DwmSetWindowAttribute(hwnd, 19, ref dark, sizeof(int));
            }
            catch { }
        }

        private void LoadFolderData()
        {
            if (!File.Exists(_filePath))
            {
                UiDialogs.ShowError(this, $"Файл не найден:\n{_filePath}", "Ошибка");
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
                    Style = FolderStyle.Custom,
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
                var items = _library.Database.GetItemsByFolderId(_folder.Id)
                    .Select(i => new ManageItemViewModel { Model = i })
                    .ToList();
                ListItems.ItemsSource = items;
                TxtEmptyHint.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
                BtnDeleteItem.IsEnabled = false;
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

            if (newName == "." || newName == ".." ||
                newName.Contains('\\') || newName.Contains('/') || newName.Contains("..") ||
                newName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            {
                UiDialogs.ShowWarning(this, "Имя содержит недопустимые символы для имени файла Windows.", "Недопустимое имя");
                return;
            }

            string oldPath = _filePath;
            string dir = Path.GetDirectoryName(_filePath)!;
            string newPath = Path.Combine(dir, $"{newName}.ffolder");

            if (string.Equals(oldPath, newPath, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            if (File.Exists(newPath))
            {
                UiDialogs.ShowWarning(this, "Файл с таким именем уже существует на рабочем столе.", "Внимание");
                return;
            }

            try
            {
                File.Move(oldPath, newPath);
                _filePath = newPath;

                _folder.DisplayName = newName;
                _library.Database.UpdateFolderDisplayName(_folder.Id, newName);

                // Notify Windows Shell about item rename so the old icon does not linger as a ghost
                SHChangeNotify(0x00020000 /* SHCNE_RENAMEITEM */, 0x0005 /* SHCNF_PATHW */, oldPath, newPath);
                UpdateDynamicIcon();

                TxtTitle.Text = $"FastFolder: {newName}";
                UiDialogs.ShowInfo(this, $"FastFolder успешно переименован в \"{newName}\"!", "Переименование");
            }
            catch (Exception ex)
            {
                UiDialogs.ShowError(this, $"Не удалось переименовать файл:\n{ex.Message}", "Ошибка");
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
                string icoPath = Path.Combine(cacheDir, $"{_folder.Id}.ico");

                var dbItems = _library.Database.GetItemsByFolderId(_folder.Id);
                var itemPaths = dbItems?.Select(i => _library.GetItemFullPath(i)).Where(p => !string.IsNullOrEmpty(p) && (File.Exists(p) || Directory.Exists(p))).Take(4).ToList();
                FastFolders.App.Icons.IconComposer.UpdateContainerIcon(newStyle, icoPath, itemPaths, _filePath, isStyleChange: false);
            }
        }

        private void BtnDeleteFolder_Click(object sender, RoutedEventArgs e)
        {
            if (_folder == null) return;

            var items = _library.Database.GetItemsByFolderId(_folder.Id);

            bool deleteFilesToo = false;
            if (items.Count > 0)
            {
                var result = UiDialogs.ConfirmYesNoCancel(
                    this,
                    $"FastFolder \"{_folder.DisplayName}\" содержит {items.Count} элемент(ов).\n\n" +
                    "Удалить также все файлы этого контейнера из библиотеки FastFolders (в Корзину Windows)?\n\n" +
                    "• Да — удалить FastFolder и все его файлы в Корзину\n" +
                    "• Нет — удалить только FastFolder (файлы останутся в библиотеке)\n" +
                    "• Отмена — не удалять",
                    "Подтверждение удаления");

                if (result == UiDialogs.Choice.Cancel) return;
                deleteFilesToo = (result == UiDialogs.Choice.Yes);
            }
            else
            {
                bool confirmEmpty = UiDialogs.Confirm(
                    this,
                    $"Вы уверены, что хотите удалить пустой FastFolder \"{_folder.DisplayName}\"?\n\n" +
                    "Объект будет перемещён в Корзину Windows.",
                    "Подтверждение удаления");

                if (!confirmEmpty) return;
            }

            try
            {
                if (deleteFilesToo)
                {
                    foreach (var item in items)
                    {
                        _library.Storage.DeleteItemSafely(item, out _);
                    }
                }

                // Move .ffolder to Recycle Bin via SHFileOperation
                SendToRecycleBin(_filePath);

                // Delete folder entry, cached icon, and empty storage directories
                _library.Database.DeleteFolder(_folder.Id);
                _library.CleanupEmptyStorageDirectories();

                try
                {
                    string ico = Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                        "FastFolders", "Cache", "Icons", $"{_folder.Id}.ico");
                    if (File.Exists(ico)) File.Delete(ico);
                }
                catch { }

                _library.Log($"[FolderManageWindow] Удален контейнер \"{_folder.DisplayName}\" ({_folder.Id}), deleteFilesToo={deleteFilesToo}.");

                Close();
            }
            catch (Exception ex)
            {
                UiDialogs.ShowError(this, $"Ошибка удаления:\n{ex.Message}", "Ошибка");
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

        private void Window_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                Close();
                e.Handled = true;
            }
        }

        private void TxtFolderName_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                BtnRename_Click(sender, e);
                e.Handled = true;
            }
        }

        private void ListItems_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
        {
            BtnDeleteItem.IsEnabled = ListItems.SelectedItem != null;
        }

        private void BtnClose_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }

        private async void BtnAddFiles_Click(object sender, RoutedEventArgs e)
        {
            if (_folder == null) return;

            var ofd = new Microsoft.Win32.OpenFileDialog
            {
                Multiselect = true,
                Title = "Выберите файлы для добавления в FastFolder"
            };

            if (ofd.ShowDialog() == true && ofd.FileNames.Length > 0)
            {
                string folderId = _folder.Id;
                var files = ofd.FileNames;
                IsEnabled = false;
                try
                {
                    await System.Threading.Tasks.Task.Run(() => _library.Storage.ImportPaths(folderId, files));
                    RefreshItemsList();
                    UpdateDynamicIcon();
                }
                finally
                {
                    IsEnabled = true;
                }
            }
        }

        private void BtnDeleteItem_Click(object sender, RoutedEventArgs e)
        {
            if (_folder == null || ListItems.SelectedItem is not ManageItemViewModel vm) return;
            var selectedItem = vm.Model;

            bool confirmDelete = UiDialogs.Confirm(
                this,
                $"Удалить элемент \"{selectedItem.DisplayName}\" из FastFolder?\n\nФайл будет перемещен в Корзину Windows.",
                "Подтверждение удаления");

            if (confirmDelete)
            {
                bool success = _library.Storage.DeleteItemSafely(selectedItem, out string? error);
                if (!success)
                {
                    UiDialogs.ShowError(this, $"Ошибка удаления:\n{error}", "Ошибка");
                    return;
                }

                RefreshItemsList();
                UpdateDynamicIcon();
            }
        }

        private void RefreshItemsList()
        {
            if (_folder == null) return;
            var items = _library.Database.GetItemsByFolderId(_folder.Id)
                .Select(i => new ManageItemViewModel { Model = i })
                .ToList();
            ListItems.ItemsSource = items;
            TxtEmptyHint.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            BtnDeleteItem.IsEnabled = false;
        }

        private void UpdateDynamicIcon()
        {
            if (_folder == null) return;
            var dbItems = _library.Database.GetItemsByFolderId(_folder.Id);
            var itemPaths = dbItems?.Select(i => _library.GetItemFullPath(i)).Where(p => !string.IsNullOrEmpty(p) && (File.Exists(p) || Directory.Exists(p))).Take(4).ToList();

            string cacheDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "FastFolders", "Cache", "Icons");
            Directory.CreateDirectory(cacheDir);
            string icoPath = Path.Combine(cacheDir, $"{_folder.Id}.ico");

            FastFolders.App.Icons.IconComposer.UpdateContainerIcon(_folder.Style, icoPath, itemPaths, _filePath);
        }
    }
}
