using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using System.Windows.Data;
using System.Windows.Threading;
using HideTray.Models;
using HideTray.Services;

namespace HideTray.ViewModels
{
    public class MainViewModel : INotifyPropertyChanged
    {
        private readonly ConfigService _configService;
        private readonly AutostartService _autostartService;
        private readonly TrayManagerService _trayManager;
        private readonly HotkeyService _hotkeyService;
        private readonly AppTrayIcon _trayIcon;

        private readonly AppSettings _settings;
        private readonly DispatcherTimer _autoHideTimer;
        private int _startupTicksLeft = 40;

        private string _searchText = string.Empty;
        private bool _showSystemIcons = false;
        private bool _isHideModeActive = false;
        private string _statusMessage = "Все значки отображаются";
        private string _hotkeyDisplayText = "Ctrl + Shift + H";
        private AutostartMode _autostartMode = AutostartMode.None;
        private bool _isClassicTrayAvailable = true;

        public ObservableCollection<TrayAppItem> TrayItems { get; } = new();
        public ICollectionView FilteredItems { get; }

        public MainViewModel(
            ConfigService configService,
            AutostartService autostartService,
            TrayManagerService trayManager,
            HotkeyService hotkeyService,
            AppTrayIcon trayIcon,
            AppSettings initialSettings)
        {
            _configService = configService;
            _autostartService = autostartService;
            _trayManager = trayManager;
            _hotkeyService = hotkeyService;
            _trayIcon = trayIcon;
            _settings = initialSettings;

            _hotkeyDisplayText = _settings.HotkeyDisplayText;
            _isHideModeActive = _settings.IsHideModeActive;
            _trayIcon.UpdateState(_isHideModeActive);

            FilteredItems = CollectionViewSource.GetDefaultView(TrayItems);
            FilteredItems.Filter = FilterItem;

            _trayIcon.ToggleRequested += ToggleHideMode;
            _hotkeyService.HotkeyPressed += ToggleHideMode;

            _startupTicksLeft = 40;
            _autoHideTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(500)
            };
            _autoHideTimer.Tick += OnAutoHideTick;
            _autoHideTimer.Start();
        }

        public string SearchText
        {
            get => _searchText;
            set
            {
                if (_searchText != value)
                {
                    _searchText = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(HasSearchText));
                    FilteredItems.Refresh();
                    NotifyEmptyStateChanged();
                }
            }
        }

        public bool HasSearchText => !string.IsNullOrWhiteSpace(_searchText);

        public bool ShowSystemIcons
        {
            get => _showSystemIcons;
            set
            {
                if (_showSystemIcons != value)
                {
                    _showSystemIcons = value;
                    OnPropertyChanged();
                    FilteredItems.Refresh();
                    NotifyEmptyStateChanged();
                }
            }
        }

        public bool IsHideModeActive
        {
            get => _isHideModeActive;
            set
            {
                if (_isHideModeActive != value)
                {
                    _isHideModeActive = value;
                    _settings.IsHideModeActive = value;
                    _configService.Save(_settings);

                    OnPropertyChanged();
                    OnPropertyChanged(nameof(StatusBadgeText));
                    OnPropertyChanged(nameof(ActionButtonText));
                    _trayIcon.UpdateState(_isHideModeActive);
                }
            }
        }

        public bool IsClassicTrayAvailable
        {
            get => _isClassicTrayAvailable;
            private set
            {
                if (_isClassicTrayAvailable != value)
                {
                    _isClassicTrayAvailable = value;
                    OnPropertyChanged();
                    NotifyEmptyStateChanged();
                }
            }
        }

        public bool IsEmptyStateVisible => FilteredItems.IsEmpty;

        public string EmptyStateTitle
        {
            get
            {
                if (!IsClassicTrayAvailable)
                    return "Классический трей не обнаружен";
                if (HasSearchText)
                    return "Ничего не найдено";
                return "Значки трея не найдены";
            }
        }

        public string EmptyStateDescription
        {
            get
            {
                if (!IsClassicTrayAvailable)
                    return "Windows 11 22H2+ использует новый XAML-трей вместо ToolbarWindow32. Скрытие классических кнопок недоступно.";
                if (HasSearchText)
                    return "Попробуйте изменить поисковый запрос или сбросить фильтр.";
                return "В системном трее пока нет подходящих значков. Нажмите «Обновить» для повторного сканирования.";
            }
        }

        public string StatusBadgeText => IsHideModeActive ? "ЗНАЧКИ СКРЫТЫ" : "ЗНАЧКИ ВИДНЫ";
        public string ActionButtonText => IsHideModeActive ? "Показать значки" : "Скрыть выбранные значки";

        public string StatusMessage
        {
            get => _statusMessage;
            set
            {
                if (_statusMessage != value)
                {
                    _statusMessage = value;
                    OnPropertyChanged();
                }
            }
        }

        public string HotkeyDisplayText
        {
            get => _hotkeyDisplayText;
            set
            {
                if (_hotkeyDisplayText != value)
                {
                    _hotkeyDisplayText = value;
                    OnPropertyChanged();
                }
            }
        }

        public AutostartMode CurrentAutostartMode
        {
            get => _autostartMode;
            private set
            {
                if (_autostartMode != value)
                {
                    _autostartMode = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(AutostartSummaryText));
                }
            }
        }

        public string AutostartSummaryText => CurrentAutostartMode switch
        {
            AutostartMode.TaskScheduler => "Автозапуск: Планировщик (быстрый)",
            AutostartMode.Registry => "Автозапуск: Реестр Windows",
            _ => "Автозапуск: Отключён"
        };

        public bool StartMinimized
        {
            get => _settings.StartMinimized;
            set
            {
                if (_settings.StartMinimized != value)
                {
                    _settings.StartMinimized = value;
                    _configService.Save(_settings);
                    OnPropertyChanged();
                }
            }
        }

        public bool AutoHideNewInstances
        {
            get => _settings.AutoHideNewInstances;
            set
            {
                if (_settings.AutoHideNewInstances != value)
                {
                    _settings.AutoHideNewInstances = value;
                    _configService.Save(_settings);
                    OnPropertyChanged();
                }
            }
        }

        public bool HasPromptedAutostart => _settings.HasPromptedAutostart;

        public void MarkAutostartPrompted()
        {
            if (!_settings.HasPromptedAutostart)
            {
                _settings.HasPromptedAutostart = true;
                _configService.Save(_settings);
            }
        }

        public Task InitializeStartupStateAsync()
        {
            _hotkeyService.Initialize();
            if (!_hotkeyService.Register(_settings.HotkeyModifiers, _settings.HotkeyKey))
            {
                StatusMessage = $"Не удалось зарегистрировать хоткей {_settings.HotkeyDisplayText} (возможно, занят другой программой)";
            }

            if (_isHideModeActive)
            {
                ApplyCurrentState();
            }

            return RefreshAutostartStatusAsync();
        }

        public async Task<bool> SetAutostartModeAsync(AutostartMode mode)
        {
            bool ok = await _autostartService.SetAutostartModeAsync(mode);
            if (ok)
            {
                CurrentAutostartMode = mode;
                _settings.StartWithWindows = mode != AutostartMode.None;
                _configService.Save(_settings);
            }
            return ok;
        }

        public async Task RefreshAutostartStatusAsync()
        {
            var mode = await _autostartService.GetCurrentModeAsync();
            CurrentAutostartMode = mode;
            _settings.StartWithWindows = mode != AutostartMode.None;
        }

        public async Task RefreshTrayItemsAsync()
        {
            var marked = new HashSet<string>(_settings.HiddenProcessNames, StringComparer.OrdinalIgnoreCase);
            var scanned = await Task.Run(() => _trayManager.ScanTrayIcons(marked));

            IsClassicTrayAvailable = _trayManager.IsClassicTrayAvailable;

            foreach (var oldItem in TrayItems)
            {
                oldItem.PropertyChanged -= OnItemPropertyChanged;
            }
            TrayItems.Clear();

            foreach (var item in scanned.OrderBy(x => x.IsSystem).ThenBy(x => x.DisplayName))
            {
                item.PropertyChanged += OnItemPropertyChanged;
                TrayItems.Add(item);
            }

            FilteredItems.Refresh();
            NotifyEmptyStateChanged();

            if (!IsClassicTrayAvailable)
            {
                StatusMessage = "Классический трей (ToolbarWindow32) не найден";
            }
            else
            {
                StatusMessage = $"Найдено значков: {scanned.Count} (сторонних: {scanned.Count(x => !x.IsSystem)})";
            }
        }

        private void OnItemPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(TrayAppItem.IsMarkedForHiding))
            {
                SaveMarkedItems();
                if (IsHideModeActive)
                {
                    ApplyCurrentState();
                }
            }
        }

        public void RestoreIconsForExit()
        {
            var targetNames = new HashSet<string>(_settings.HiddenProcessNames, StringComparer.OrdinalIgnoreCase);
            _trayManager.ApplyHideState(targetNames, false);
        }

        public void DisableHideMode()
        {
            RestoreIconsForExit();
            IsHideModeActive = false;
            UpdateItemsHiddenFlags(new HashSet<string>(StringComparer.OrdinalIgnoreCase));
            StatusMessage = "Скрытые значки трея восстановлены";
        }

        public void RestoreAllIconsEmergency()
        {
            _trayManager.RestoreAllNonSystemIcons();
            IsHideModeActive = false;

            foreach (var item in TrayItems)
            {
                if (!item.IsSystem)
                {
                    item.IsCurrentlyHidden = false;
                }
            }

            StatusMessage = "Все сторонние значки трея принудительно восстановлены";
        }

        public void SelectAll(bool select)
        {
            foreach (var item in TrayItems)
            {
                if (!item.IsSystem || ShowSystemIcons)
                {
                    item.PropertyChanged -= OnItemPropertyChanged;
                    item.IsMarkedForHiding = select;
                    item.PropertyChanged += OnItemPropertyChanged;
                }
            }

            SaveMarkedItems();
            if (IsHideModeActive)
            {
                ApplyCurrentState();
            }
        }

        private void SaveMarkedItems()
        {
            var savedSet = new HashSet<string>(_settings.HiddenProcessNames, StringComparer.OrdinalIgnoreCase);

            foreach (var item in TrayItems)
            {
                string key = !string.IsNullOrEmpty(item.IconKey)
                    ? item.IconKey
                    : item.ProcessName.ToLowerInvariant();
                string legacyProcKey = item.ProcessName.ToLowerInvariant();

                if (item.IsMarkedForHiding)
                {
                    savedSet.Add(key);
                }
                else
                {
                    savedSet.Remove(key);
                }

                // Migrate legacy plain-process key to specific IconKeys so unchecked sibling icons are not re-matched
                if (!string.Equals(key, legacyProcKey, StringComparison.OrdinalIgnoreCase))
                {
                    savedSet.Remove(legacyProcKey);
                }
            }

            _settings.HiddenProcessNames = savedSet.ToList();
            _configService.Save(_settings);
        }

        public void ToggleHideMode()
        {
            bool nextState = !IsHideModeActive;
            var targetKeys = new HashSet<string>(_settings.HiddenProcessNames, StringComparer.OrdinalIgnoreCase);

            bool ok = _trayManager.ApplyHideState(targetKeys, nextState);
            IsClassicTrayAvailable = _trayManager.IsClassicTrayAvailable;

            if (!ok)
            {
                IsHideModeActive = false;
                StatusMessage = "Классический трей (ToolbarWindow32) не найден (Windows 11 22H2+ не поддерживается)";
                return;
            }

            IsHideModeActive = nextState;
            UpdateItemsHiddenFlags(targetKeys);

            StatusMessage = IsHideModeActive
                ? $"Скрыто выбранных приложений: {_settings.HiddenProcessNames.Count}"
                : "Все значки возвращены в трей";
        }

        private void ApplyCurrentState()
        {
            var targetKeys = new HashSet<string>(_settings.HiddenProcessNames, StringComparer.OrdinalIgnoreCase);
            bool ok = _trayManager.ApplyHideState(targetKeys, IsHideModeActive);
            IsClassicTrayAvailable = _trayManager.IsClassicTrayAvailable;

            if (!ok && IsHideModeActive)
            {
                IsHideModeActive = false;
                return;
            }

            UpdateItemsHiddenFlags(targetKeys);
        }

        private void UpdateItemsHiddenFlags(HashSet<string> targetKeys)
        {
            foreach (var item in TrayItems)
            {
                bool matches = targetKeys.Contains(item.IconKey) || targetKeys.Contains(item.ProcessName.ToLowerInvariant());
                item.IsCurrentlyHidden = IsHideModeActive && matches;
            }
        }

        private void OnAutoHideTick(object? sender, EventArgs e)
        {
            if (_startupTicksLeft > 0)
            {
                _startupTicksLeft--;
                if (_startupTicksLeft == 0)
                {
                    _autoHideTimer.Interval = TimeSpan.FromSeconds(Math.Max(1, _settings.AutoHideIntervalSec));
                }
            }

            if (IsHideModeActive && AutoHideNewInstances && _settings.HiddenProcessNames.Count > 0)
            {
                var targetKeys = new HashSet<string>(_settings.HiddenProcessNames, StringComparer.OrdinalIgnoreCase);
                _trayManager.ApplyHideState(targetKeys, true);
            }
        }

        public void SuspendHotkey() => _hotkeyService.Suspend();
        public void ResumeHotkey() => _hotkeyService.Resume();

        public bool UpdateHotkey(uint modifiers, int vk, string displayText)
        {
            if (!_hotkeyService.Register(modifiers, vk))
            {
                StatusMessage = $"Комбинация {displayText} занята другой программой";
                return false;
            }

            _settings.HotkeyModifiers = modifiers;
            _settings.HotkeyKey = vk;
            _settings.HotkeyDisplayText = displayText;
            HotkeyDisplayText = displayText;

            _configService.Save(_settings);
            StatusMessage = $"Хоткей обновлен: {displayText}";
            return true;
        }

        private bool FilterItem(object obj)
        {
            if (obj is not TrayAppItem item) return false;

            if (!ShowSystemIcons && item.IsSystem) return false;

            if (string.IsNullOrWhiteSpace(SearchText)) return true;

            string query = SearchText.Trim();
            return item.DisplayName.Contains(query, StringComparison.OrdinalIgnoreCase)
                || item.ProcessName.Contains(query, StringComparison.OrdinalIgnoreCase)
                || item.Tooltip.Contains(query, StringComparison.OrdinalIgnoreCase);
        }

        private void NotifyEmptyStateChanged()
        {
            OnPropertyChanged(nameof(IsEmptyStateVisible));
            OnPropertyChanged(nameof(EmptyStateTitle));
            OnPropertyChanged(nameof(EmptyStateDescription));
        }

        public event PropertyChangedEventHandler? PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string? name = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }
    }
}
