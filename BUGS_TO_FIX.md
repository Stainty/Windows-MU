# DesktopPresets — Оставшиеся баги и регрессии (раунд 2)

Обновлено по итогам повторного код-ревью после правок раунда 1. Сборка `DesktopPresets.sln` проходит без ошибок и предупреждений, основная часть задач закрыта (включая тулбар `SnapshotWizardWindow`, `QuickSelectorWindow`, `OperationCanceledException`, `SemaphoreSlim` и `MessageDialog`). Ниже перечислены **только оставшиеся и вновь появившиеся проблемы**.

**Не ломать:** горизонтальный скроллбар таблицы `WindowsGrid` в `SnapshotWizardWindow` пользователя устраивает, оставлять как есть.

---

## 1. Критический баг

### 1. Сломанная конвертация `rcNormalPosition` для свёрнутых и развёрнутых окон на других мониторах
- **Файлы:**
  - `src/DesktopPresets.App/Win32/WindowDiscovery.cs:145-156` (`TryCaptureWindow`)
  - `src/DesktopPresets.App/Win32/WindowPlacementService.cs:104-110` (`ApplyPlacement`)
- **Причина:**
  1. Win32 `WINDOWPLACEMENT.rcNormalPosition` хранится в координатах рабочей области относительно начала виртуального экрана **со смещением только на панель задач монитора** `(work.Left - monitor.MonitorArea.Left, work.Top - monitor.MonitorArea.Top)`, а НЕ относительно `(work.Left, work.Top)`.
  2. `WindowDiscovery.cs:149-155` прибавляет `work.Left` / `work.Top` ко всем свёрнутым и развёрнутым окнам: на втором мониторе (например, `work.Left = 1920`, `normal.Left = 2020`) `sourceRect.Left` становится `3940`, и `ComputeRelativeBounds` обрезает его к краю экрана.
  3. `WindowPlacementService.cs:104-110` вычитает `work.Left` / `work.Top` при записи `rcNormalPosition` для свёрнутого окна, перенося его с второго монитора на основной.
- **Что сделать:** использовать смещение панели задач целевого монитора `offsetX = work.Left - monitor.MonitorArea.Left`, `offsetY = work.Top - monitor.MonitorArea.Top` (при чтении прибавлять `offsetX`/`offsetY`, при записи в `rcNormalPosition` — вычитать `offsetX`/`offsetY`).

---

## 2. Высокий приоритет

### 2. Splash-экраны всё ещё завершают ожидание окна раньше времени
- **Файлы:**
  - `src/DesktopPresets.App/Win32/WindowIdentityMatcher.cs:40-43` (`Match`)
  - `src/DesktopPresets.App/Services/ActivationCoordinator.cs:239`
- **Причина:** `NarrowByClassAndTitle` вызывается только при `candidates.Count > 1`. Если приложение сначала показывает временный splash-экран (пока он единственное окно процесса), `Match` сразу возвращает `Matched`, цикл ожидания прерывается и двигает splash-окно вместо главного окна `spec.ClassName`.
- **Что сделать:** если у `WindowSpec` заданы `ClassName` или непустой `TitleHint` и единственное окно-кандидат имеет явно другой класс (или отличается от сохранённого `ClassName`, когда окно только что запущено), не считать такой splash-экран финальным совпадением до истечения таймаута.

---

## 3. Средний приоритет

### 3. Прямое присваивание `tb.Text` в `SettingsWindow` ломает `OneWay`-привязку хоткеев
- **Файлы:**
  - `src/DesktopPresets.App/Views/SettingsWindow.xaml:163`
  - `src/DesktopPresets.App/Views/SettingsWindow.xaml.cs:130, 138, 167, 176, 218`
- **Причина:** поле хоткея привязано через `Text="{Binding HotkeyDisplay, Mode=OneWay}"`. При фокусе `OnHotkeyBoxGotFocus` присваивает `tb.Text = "Нажмите клавиши…"` — в WPF прямое присвоение `Text` разрушает `OneWay`-привязку, из-за чего последующие клики по кнопке `✕` (`OnClearHotkeyClick`) или «По умолчанию» (`OnAssignDefaultHotkeysClick`) перестают обновлять текст в поле.
- **Что сделать:** вместо прямой записи в `tb.Text` менять свойство в `HotkeyRow` (с `INotifyPropertyChanged`) или использовать watermark/overlay поверх `TextBox` (либо `BindingOperations` / `TwoWay` + отдельное состояние захвата).

### 4. Гонка самоудаления в деинсталляторе `DesktopPresets-Uninstall.exe`
- **Файл:** `src/DesktopPresets.Setup/MainWindow.xaml.cs:74-93` (`RunUninstall`)
- **Причина:** `cmd.exe /c timeout /t 2 /nobreak >nul & rmdir /s /q "{installDir}"` запускается с `CreateNoWindow = true, UseShellExecute = false` **до** блокирующего `MessageBox.Show`. Без консоли `timeout.exe` завершается ошибкой перенаправления ввода сразу же, а пока открыт `MessageBox`, EXE заблокирован и `rmdir /s /q` не может удалить папку.
- **Что сделать:** запускать скрипт отложенного удаления **после** закрытия `MessageBox.Show` перед завершением процесса, и вместо `timeout /t 2` использовать `ping 127.0.0.1 -n 3 >nul` (работает без консоли), предварительно проверив, что `installDir` — безопасная папка установки.

### 5. Нет fallback `WorkingDirectory` для `.bat` на UNC-путях
- **Файл:** `src/DesktopPresets.App/Services/ProcessLaunchService.cs:27-34, 94-104`
- **Причина:** при запуске `.bat` с сетевой шары (`\\server\share\script.bat`) без явно заданного `WorkingDirectory` подставляется UNC-путь, который `cmd.exe` не поддерживает в качестве текущей директории.
- **Что сделать:** если итоговый `WorkingDirectory` начинается с `\\` (UNC), подставлять `Environment.SystemDirectory` (или запускать через `pushd` / указывать системную папку).

### 6. Во вкладке «Окна» всё ещё показывается `DISPLAY1` вместо дружественного имени монитора
- **Файлы:** `src/DesktopPresets.App/Models/WindowSpec.cs:50-53` (`MonitorDisplay`), `src/DesktopPresets.App/Win32/MonitorService.cs:58-69` (`GetFriendlyMonitorName`)
- **Причина:** метод `MonitorService.GetFriendlyMonitorName` реализован, но нигде не вызывается, а `MonitorDisplay` лишь обрезает `\\.\`.
- **Что сделать:** сохранять/подставлять дружественное имя монитора (через `MonitorService.GetFriendlyMonitorName` или словарь мониторов).

---

## 4. Низкий приоритет

1. **`QuickSelectorWindow.xaml.cs:124, 166`**: строка `SubtitleText.Text = "Запуск отменён."` мгновенно затирается в блоке `finally` возвратом `DefaultSubtitle`.
2. **`QuickSelectorWindow.xaml.cs:51-58`**: `Dispatcher.BeginInvoke` с приоритетом `Normal` может сработать до генерации контейнеров `ItemsControl` (`Loaded` / `DispatcherPriority.Loaded` надёжнее).
3. **`App.xaml.cs:152, 168-182`**: `RunDefaultPresetOnStartupAsync` вызывается без `await`/`try-catch` (unobserved task при исключении).
4. **`ActivationCoordinator.cs:105, 118-121`**: при двух одинаковых `EXE` в `LaunchActions` ветка `alreadyRunning` не проверяет `launchedExePaths`.
5. **`SnapshotWizardWindow.xaml.cs:135-167, 207-212`**: текст кнопки «Выбрать все / Снять все» не обновляется при ручном добавлении или переключении отдельных чекбоксов в таблице.
6. **Мелкий полиш**: в `SPEC.md:26` указан лимит `6` для быстрого селектора, а в UI/коде `9`; в `src/DesktopPresets.Setup/App.xaml:32` остался старый `ThemeTextMutedBrush` `#64748B`; в `LaunchActionDialog.xaml.cs:87-106` при смене `Kind` (`EXE`/`URL`) диалог не подправляет позицию при изменении высоты; у `DWMWA_EXTENDED_FRAME_BOUNDS` vs `SetWindowPos` есть ~7px компенсация невидимой тени рамки при восстановлении.
