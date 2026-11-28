using System;
using System.IO;
using System.Windows;
using FastFolders.Core.Storage;

namespace FastFolders.App.Views
{
    public partial class FirstRunWindow : Window
    {
        public string? SelectedLibraryPath { get; private set; }

        public FirstRunWindow()
        {
            InitializeComponent();

            string defaultPath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                "FastFolders Library");

            TxtPath.Text = defaultPath;
        }

        private void BtnBrowse_Click(object sender, RoutedEventArgs e)
        {
            using var dialog = new System.Windows.Forms.FolderBrowserDialog
            {
                Description = "Выберите папку для библиотеки FastFolders",
                UseDescriptionForTitle = true,
                SelectedPath = Directory.Exists(TxtPath.Text) ? TxtPath.Text : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)
            };

            if (dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK)
            {
                string path = dialog.SelectedPath;
                if (!path.EndsWith("FastFolders Library", StringComparison.OrdinalIgnoreCase))
                {
                    path = Path.Combine(path, "FastFolders Library");
                }
                TxtPath.Text = path;
            }
        }

        private void BtnContinue_Click(object sender, RoutedEventArgs e)
        {
            string chosenPath = TxtPath.Text.Trim();
            if (string.IsNullOrWhiteSpace(chosenPath))
            {
                UiDialogs.ShowWarning(this, "Пожалуйста, укажите путь к папке библиотеки.", "Внимание");
                return;
            }

            try
            {
                var library = new LibraryManager(chosenPath);
                library.InitializeStructure();

                var config = ConfigManager.LoadConfig();
                config.LibraryPath = chosenPath;
                ConfigManager.SaveConfig(config);

                SelectedLibraryPath = chosenPath;
                DialogResult = true;
                Close();
            }
            catch (Exception ex)
            {
                UiDialogs.ShowError(this, $"Не удалось создать библиотеку в указанном месте:\n{ex.Message}", "Ошибка");
            }
        }

        private void BtnCancel_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }
    }
}
