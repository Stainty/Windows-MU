# DesktopPresets — Список багов и UI/UX-правок к исправлению

Документ подготовлен по итогам код-ревью, UI/UX-аудита и ручной проверки.
**Важно для исполнителя:** в `SnapshotWizardWindow` горизонтальная прокрутка таблицы `WindowsGrid` пользователя устраивает, но обязательно исправьте обрезание кнопки **«Обновить список окон»** на верхней панели инструментов и перехват `Enter`/`Esc` при редактировании ячейки.

---

## 1. Критические баги (краши, DPI, гонки, Win32)

### 1. Необработанное `OperationCanceledException` при отмене активации и пустые «замечания»
- **Файлы:**
  - `src/DesktopPresets.App/Services/ActivationCoordinator.cs:32-33, 64, 79, 88, 155` (`ActivateAsync`)
  - `src/DesktopPresets.App/Views/MainWindow.xaml.cs:452-477` (`OnActivatePresetClick`)
  - `src/DesktopPresets.App/Views/QuickSelectorWindow.xaml.cs:79-124` (`OnPresetButtonClick`)
  - `src/DesktopPresets.App/App.xaml.cs:373-411` (`OnPresetHotkeyTriggered`)
  - `src/DesktopPresets.App/Models/ActivationReport.cs:27` (`HasErrors`)
- **Причина:**
  1. `ActivateAsync` передаёт `cancellationToken` в `Task.Run(..., cancellationToken)` без `try/catch (OperationCanceledException)`. Все три вызывающих UI-метода — `async void` с `try/finally` и **без `catch`**, поэтому отмена во время очереди `Task.Run` роняет приложение в `DispatcherUnhandledException`.
  2. `ActivationReport.HasErrors` включает `WasCancelled`, поэтому `QuickSelectorWindow` и `OnPresetHotkeyTriggered` при отмене без ошибок показывают предупреждение «Пресет ... выполнен с замечаниями:» с пустым списком деталей.
- **Что сделать:**
  - Перехватывать `OperationCanceledException` внутри `ActivateAsync` (выставляя `wasCancelled = true`) и добавить `catch (Exception ex)` с логированием в `async void`-обработчики.
  - Отдельно обрабатывать `report.WasCancelled` в UI (не показывать «выполнено с замечаниями» при пустом списке ошибок).

### 2. Отсутствует `PerMonitorV2` в `app.manifest` + поломка координат для свёрнутых окон и мультимонитора
- **Файлы:**
  - `src/DesktopPresets.App/app.manifest:1-17`
  - `src/DesktopPresets.App/Win32/WindowDiscovery.cs:110-176` (`TryCaptureWindow`, `ComputeRelativeBounds`)
  - `src/DesktopPresets.App/Win32/WindowPlacementService.cs:75-154` (`ApplyPlacement`)
- **Причина:**
  1. `<ApplicationHighDpiMode>` в `.csproj` не включает `PerMonitorV2` для WPF без секции `<windowsSettings><dpiAwareness>` в `app.manifest` — на смешанных DPI-мониторах координаты виртуализируются.
  2. Для свёрнутых/развёрнутых окон `placement.rcNormalPosition` возвращается в **координатах рабочей области** (со смещением панели задач), а `ComputeRelativeBounds` вычитает `work.Left`/`work.Top` экрана.
  3. Для свёрнутых окон (`(-32000, -32000)`) `MonitorFromWindow` выбирает ближайший к `-32000` монитор вместо монитора, содержащего `rcNormalPosition`.
  4. `GetWindowRect` захватывает невидимую ~7px рамку тени DWM, а `ApplyPlacement` пропускает уже свёрнутые (`IsIconic`) окна и вызывает `SetWindowPos` только один раз при переносе между мониторами с разным DPI.
- **Что сделать:**
  - Добавить `PerMonitorV2` в `app.manifest` (и манифест в `DesktopPresets.Setup`).
  - Для видимых обычных окон использовать `DwmGetWindowAttribute(DWMWA_EXTENDED_FRAME_BOUNDS)` (или корректно работать через `SetWindowPlacement`).
  - Для свёрнутых окон определять монитор по `placement.rcNormalPosition` (`MonitorFromRect`), а не по `MonitorFromWindow`.
  - При переносе окна на монитор с другим DPI повторно применять позицию после `WM_DPICHANGED` (или использовать `SetWindowPlacement`).

### 3. Гонка параллельных активаций и мутации `Preset` из UI-потока
- **Файлы:**
  - `src/DesktopPresets.App/Services/ActivationCoordinator.cs:37, 113`
  - `src/DesktopPresets.App/App.xaml.cs:166-180, 373-411`
  - `src/DesktopPresets.App/Views/MainWindow.xaml.cs:452-477`
  - `src/DesktopPresets.App/Views/QuickSelectorWindow.xaml.cs:79-124`
- **Причина:** у каждого места запуска свой независимый флаг (`_isHotkeyActivating`, `_activationCts`, `_cts`, и ни одного на `RunDefaultPresetOnStartupAsync`). Параллельный вызов (например, хоткей + главное окно) запускает дубликаты приложений, а редактирование списков пресета на UI-потоке во время фоновой активации приводит к `Collection was modified`.
- **Что сделать:** централизовать блокировку активации (`SemaphoreSlim(1, 1)` или единый активный `CancellationTokenSource` в `ActivationCoordinator`) и делать снимок коллекций `LaunchActions` / `Windows` в начале `ActivateAsync`.

### 4. `WaitForExit(timeout)` + безусловный `.ExitCode` и риск deadlock в `schtasks.exe`
- **Файлы:**
  - `src/DesktopPresets.App/Services/StartupService.cs:45-64, 172-230` (`IsFastStartupTaskEnabled`, `RunSchtasksWithOptionalElevation`)
  - `src/DesktopPresets.Setup/MainWindow.xaml.cs:234-305` (`DeleteFastStartupTaskIfExists`, `RunSchtasks`)
- **Причина:**
  1. При превышении таймаута `WaitForExit` чтение `process.ExitCode` выбрасывает `InvalidOperationException`; в `DeleteFastStartupTaskIfExists` нет `try/catch` и `using` для `query`.
  2. `RedirectStandardOutput = true` и `RedirectStandardError = true` без вычитывания потоков могут заблокировать процесс на заполнении буфера.
  3. `<UserId>` в XML задачи формируется как `UserDomainName\UserName`, что ломается на некоторых Microsoft/Entra ID аккаунтах.
- **Что сделать:** проверять возвращаемый `bool` у `WaitForExit(...)` (и завершать процесс при таймауте); не перенаправлять нечитаемые потоки (или читать их); использовать SID (`WindowsIdentity.GetCurrent().User?.Value`) в `<UserId>`; в `Setup` добавить регистрацию деинсталлятора в `HKCU\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\DesktopPresets` и режим `--uninstall`.

---

## 2. Высокий приоритет (логика пресетов, матчинг, настройки, установка)

### 5. Удаление `LaunchAction` не отменяет автозапуск программы при активации
- **Файлы:**
  - `src/DesktopPresets.App/Views/MainWindow.xaml.cs:321-332` (`OnRemoveActionClick`)
  - `src/DesktopPresets.App/Services/ActivationCoordinator.cs:121-162`
- **Причина:** снимок создаёт и `LaunchAction`, и `WindowSpec` со скрытым флагом `AutoLaunchIfMissing = true`. После удаления `LaunchAction` ветка `spec.AutoLaunchIfMissing` всё равно запускает `spec.ExecutablePath`, а в UI вкладки **«Окна»** этот флаг нельзя ни увидеть, ни отключить.
- **Что сделать:** при удалении `LaunchAction` сбрасывать `AutoLaunchIfMissing = false` и `LaunchActionId = null` у связанных `WindowSpec`, и/или показать колонку/переключатель `Автозапуск` во вкладке **«Окна»**.

### 6. Повторный запуск обёрток (`steam.exe`), свёрнутых в трей приложений и путаница UWP
- **Файлы:**
  - `src/DesktopPresets.App/Services/ActivationCoordinator.cs:33, 50-52, 138-143`
  - `src/DesktopPresets.App/Win32/WindowDiscovery.cs:84, 138-163`
  - `src/DesktopPresets.App/Win32/WindowIdentityMatcher.cs:24-71`
- **Причина:**
  1. `alreadyRunning` проверяет только видимые окна (`initialWindows`), пропуская приложения в трее, на других виртуальных рабочих столах и лаунчеры-обёртки (`steam.exe` -> `steamwebhelper.exe`).
  2. Все UWP/Store-приложения определяются как `ApplicationFrameHost.exe` с `AutoLaunchIfMissing = true`.
  3. Цикл ожидания в `ActivationCoordinator` выходит досрочно при статусе `WindowMatchStatus.Ambiguous` или на временных splash-экранах.
  4. `WindowDiscovery` отбрасывает окна с `GW_OWNER != IntPtr.Zero` даже при наличии `WS_EX_APPWINDOW`.
- **Что сделать:** проверять запущенные процессы (`QueryFullProcessImageNameW` / `Process.GetProcesses`) для `LaunchIfMissing`; помечать `ApplicationFrameHost.exe` с `AutoLaunchByDefault = false` (или разрешать AUMID); не считать `Ambiguous` завершённым до дедлайна; пропускать `WS_EX_APPWINDOW` в `WindowDiscovery`.

### 7. Удаление пресета оставляет глобальный хоткей в системе и `DefaultPresetId`
- **Файлы:**
  - `src/DesktopPresets.App/Services/PresetManager.cs:170-174` (`Delete`)
  - `src/DesktopPresets.App/App.xaml.cs:327-371`
- **Причина:** при удалении пресета его запись остаётся в `_settings.HotkeyBindings`, хоткей не снимается через `RegisterHotkeys`, а `_settings.DefaultPresetId` не очищается.
- **Что сделать:** добавить событие `PresetDeleted` в `PresetManager`, удалять привязанный хоткей и сбрасывать `DefaultPresetId` с сохранением `_settings` и перерегистрацией хоткеев.

### 8. Бесконечный цикл бэкапов `settings.json` и немедленное сохранение в `SettingsWindow`
- **Файлы:**
  - `src/DesktopPresets.App/Services/SettingsService.cs:65-83` (`BackupCorruptedAndReturnDefault`)
  - `src/DesktopPresets.App/Views/SettingsWindow.xaml.cs:307-314` (`OnFastStartupClick`)
- **Причина:**
  1. В строке 73 вызывается `File.Copy` вместо `File.Move`, поэтому битый `settings.json` остаётся на месте и порождает новый `.corrupted.*` при каждом запуске.
  2. `OnFastStartupClick` сразу меняет и сохраняет `_settings` на диск, даже если пользователь потом нажмёт «Отмена».
- **Что сделать:** использовать `File.Move(..., overwrite: true)` (как в `PresetRepository`) и не сохранять посторонние поля в `OnFastStartupClick` до нажатия «Сохранить».

### 9. Поток завершения в `ExitApplication`, парсинг браузеров в `UrlLaunchService` и `ProcessLaunchService`
- **Файлы:**
  - `src/DesktopPresets.App/App.xaml.cs:182-209, 413-431` (`StartActivationListener`, `ExitApplication`)
  - `src/DesktopPresets.App/Services/UrlLaunchService.cs:51, 81-150`
  - `src/DesktopPresets.App/Services/ProcessLaunchService.cs:21-47`
- **Что сделать:**
  - В `ExitApplication` дожидаться выхода потока `StartActivationListener` (`thread.Join(500)`) перед `_activateEvent?.Dispose()`.
  - В `UrlLaunchService.CleanCommandPath` обрезать некавыченные пути по `.exe` (и проверять `RegistryView.Registry32`), а чтение `process.Id` обернуть в `try/catch`.
  - В `ProcessLaunchService` разрешать команды без пути из `PATH` (например `notepad.exe`, `wt.exe`) и безопасно задавать `WorkingDirectory` для UNC-путей.

---

## 3. UI/UX-правки (подтверждено пользователем)

### 10. `SnapshotWizardWindow`: обрезается кнопка «Обновить список окон» и `Enter`/`Esc` закрывает окно из ячейки
- **Файлы:**
  - `src/DesktopPresets.App/Views/SnapshotWizardWindow.xaml:81-105, 109-191`
  - `src/DesktopPresets.App/Views/SnapshotWizardWindow.xaml.cs:29-40, 170-202`
- **Причина:**
  1. Тулбар в `DockPanel` (`Название пресета` с `Width="260"` + 3 кнопки) требует ~996px при доступной ширине окна `924px` (и `744px` при `MinWidth="780"`), из-за чего правая кнопка **«Обновить список окон»** обрезается.
  2. Нажатие `Enter` или `Esc` при редактировании ячейки **«Название в пресете»** активирует `IsDefault="True"` / `IsCancel="True"` у кнопок диалога и закрывает мастер целиком.
- **Что сделать:**
  - Перестроить тулбар (например, уменьшить `PresetNameTextBox` / сделать адаптивный `Grid` со звёздочкой, компактнее подписать кнопки или перенести кнопки в две аккуратные группы/строку), чтобы все 3 кнопки полностью помещались даже на `MinWidth="780"`. Горизонтальная прокрутка в `WindowsGrid` пользователя устраивает.
  - В `WindowsGrid.PreviewKeyDown` при активном редактировании ячейки (`IEditableCollectionView.IsEditingItem`) не отдавать `Enter`/`Esc` кнопкам окна. Добавить кнопку «Выбрать все / Снять все».

### 11. `SettingsWindow`: ловушка `Tab` и `IME`/`AltGr` в захвате хоткея
- **Файл:** `src/DesktopPresets.App/Views/SettingsWindow.xaml.cs:142-208` (`OnHotkeyBoxPreviewKeyDown`)
- **Причина:** `e.Handled = true` ставится до проверки `Key.Tab`, блокируя навигацию с клавиатуры и вызывая ошибку про модификатор; при русской/IME раскладке приходит `Key.ImeProcessed`.
- **Что сделать:** пропускать `Key.Tab` без модификаторов (`e.Handled = false; return;`), разворачивать `Key.ImeProcessed -> e.ImeProcessedKey`, и улучшать форматирование клавиш вместо сырых `Oem1`/`OemPlus`.

### 12. `QuickSelectorWindow`: захардкоженные цвета, мёртвый `CornerRadius`, `(0 окон)`, фокус и закрытие
- **Файлы:**
  - `src/DesktopPresets.App/Views/QuickSelectorWindow.xaml:16-164`
  - `src/DesktopPresets.App/Views/QuickSelectorWindow.xaml.cs:46-77`
  - `src/DesktopPresets.App/Models/Preset.cs:20` (`SummaryText`)
- **Причина:**
  1. Цвета захардкожены в hex вместо `{DynamicResource Theme...Brush}`; `<Button.Resources><Style TargetType="Border"><Setter Property="CornerRadius" Value="8"/></Style></Button.Resources>` игнорируется глобальным шаблоном из `App.xaml`; `DropShadowEffect` (`BlurRadius="18"`) обрезается о `Margin="12"`.
  2. `Preset.SummaryText` считает только `Windows.Count` — пресет из 4 действий запуска пишет `(0 окон)`.
  3. Не ставится фокус на первую карточку, нет быстрых клавиш `1–9`, а окно `Topmost` не скрывается при клике мимо (`Deactivated`).
- **Что сделать:** перевести на `DynamicResource`, поправить отступ тени (`Margin="22"` или меньше `BlurRadius`) и стиль кнопок; показывать в `SummaryText` количество действий и окон; добавить выбор клавишами `1–9` и автоскрытие по `Deactivated` (когда не идёт активация и не открыт `MessageDialog`).

### 13. `MainWindow`: сырые строки в таблице, порядок в быстром селекторе и лишние диалоги
- **Файлы:**
  - `src/DesktopPresets.App/Views/MainWindow.xaml:123-141, 162-166, 207-276`
  - `src/DesktopPresets.App/Views/MainWindow.xaml.cs:166-548`
  - `src/DesktopPresets.App/App.xaml.cs:119-163`
- **Что сделать:**
  - Во вкладке **«Окна»** выводить локализованные названия вместо `Normal`/`Maximized` и дружественное имя монитора вместо `\\.\DISPLAY1`.
  - Добавить возможность менять порядок пресетов для быстрого селектора (`QuickSelectorOrder`) и согласовать лимит (в UI «до 9», в `SPEC.md` — 6).
  - В `LaunchActionsGrid` начинать перетаскивание только со строки `DataGridRow` (не со скроллбара), разрешить drop в конец списка и открывать редактирование по двойному клику.
  - При 100% успешной активации показывать статус в футере без модального окна; добавить пустое состояние при 0 пресетах с кнопкой создания снимка; не показывать навязчивый модальный вопрос про быстрый запуск после установки, если пользователь уже выбрал вариант в `Setup`.

### 14. Читаемость `ThemeTextMutedBrush`, копирование текста в `MessageDialog` и `WindowChrome`
- **Файлы:**
  - `src/DesktopPresets.App/Services/ThemeManager.cs:52, 96-105`
  - `src/DesktopPresets.App/Views/MessageDialog.xaml:84-90`
  - `src/DesktopPresets.App/Views/MainWindow.xaml:44-48`, `SnapshotWizardWindow.xaml:44-48`
  - `src/DesktopPresets.App/Views/LaunchActionDialog.xaml.cs:23-128`
- **Что сделать:**
  - Поднять контраст `ThemeTextMutedBrush` (`#64748B` -> `#8496AD`) и вызывать `.Freeze()` на кистях в `ThemeManager`.
  - В `MessageDialog` заменить `TextBlock` на read-only `TextBox` без рамки, чтобы пользователь мог выделить и скопировать путь или текст ошибки.
  - Заменить символы `🗖`/`🗗`/`—`/`✕` в заголовках на векторные `<Path>` и в `LaunchActionDialog` добавить разрешение `.lnk` + аккуратное позиционирование при смене типа действия.
