# docs/ARCHITECTURE.md — Архитектура и решения Stage 0

Документ фиксирует результаты исследования **Stage 0** для утилиты **Desktop Presets**: выбранную платформу, Win32 API, правила запуска EXE/BAT/URL, структуру проекта, модель данных, ограничения и риски.

---

## 1. Целевая платформа и .NET Runtime

- **Целевые ОС:** Windows 10 x64 и Windows 11 x64.
  - Фактически проверено на машине разработки: `Microsoft Windows NT 10.0.19045.0` (Windows 10 22H2 x64).
- **Выбор .NET:**
  - Локально установлен **.NET 8 SDK (`8.0.101`)**; .NET 10 SDK на машине не установлен.
  - Для реализации выбирается **`net8.0-windows`** (WPF + `UseWindowsForms` для `NotifyIcon`) с публикацией **`self-contained`** под `win-x64`, чтобы приложение не зависело от установленного на компьютере пользователя runtime.
  - *Примечание:* переход на `.NET 10 LTS` возможен позже при установке .NET 10 SDK, однако по политике поддержки Microsoft для .NET 10 ранние сборки Windows 11 (21H2, 22H2) уже не входят в поддерживаемую матрицу, поэтому `net8.0-windows` обеспечивает более предсказуемое покрытие целевых Windows 10/11.
- **DPI Awareness:**
  - В манифесте приложения (`app.manifest`) обязательно задаётся `PerMonitorV2` (`<dpiAwareness>PerMonitorV2</dpiAwareness>`), чтобы Win32-координаты окон и мониторов не подвергались системной DPI-виртуализации.

---

## 2. Win32 API: обнаружение, идентификация, мониторы и размещение

### 2.1. Перечисление и фильтрация окон (`WindowDiscovery`)
- `EnumWindows` — перебор всех верхнеуровневых `HWND`.
- Базовая фильтрация пользовательских окон:
  - `IsWindowVisible(hwnd)` == `true`.
  - Исключение окон собственного процесса (`GetWindowThreadProcessId` != `Environment.ProcessId`).
  - Исключение «скрытых» (cloaked) окон UWP и других виртуальных рабочих столов через `DwmGetWindowAttribute(hwnd, DWMWA_CLOAKED, ...)`: если значение != 0, окно пропускается.
  - Исключение служебных/вспомогательных окон по стилям (`GetWindowLongPtr(hwnd, GWL_EXSTYLE)`): отсекаются `WS_EX_TOOLWINDOW` и `WS_EX_NOACTIVATE` (кроме явно выбранных вручную).
  - Исключение дочерних/владеемых диалогов (`GetWindow(hwnd, GW_OWNER) != IntPtr.Zero`), если у окна нет собственного заголовка/признаков основного окна.
  - Проверка ненулевых размеров и непустого заголовка (`GetWindowTextLengthW` > 0).

### 2.2. Идентификация процесса и окна (`WindowIdentityMatcher`)
- `GetWindowThreadProcessId(hwnd, out pid)`.
- Получение пути к EXE: `OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid)` + `QueryFullProcessImageNameW`.
  - Использование `PROCESS_QUERY_LIMITED_INFORMATION` работает без прав администратора для обычных процессов.
  - Если процесс запущен с повышенными правами (elevated) или защищён (PPL), `OpenProcess` вернёт `ERROR_ACCESS_DENIED` — такие окна корректно помечаются как недоступные для управления (без попыток обхода UAC/UIPI).
- Дополнительные признаки: `Process.ProcessName`, заголовок окна (`GetWindowTextW`), класс окна (`GetClassNameW`).
- **Важно:** PID не сохраняется в пресет как долговременный идентификатор (он меняется при каждом запуске). Основной ключ сопоставления: `executablePath` (без учёта регистра) + `processName`, вспомогательный признак — `titleHint` (подстрока/совпадение заголовка) и класс окна.
- **Неоднозначность:** если найдено несколько подходящих окон одного процесса и их невозможно однозначно сопоставить с сохранёнными записями, случайное окно **не перемещается** — в отчёте активации фиксируется предупреждение.

### 2.3. Мониторы и геометрия (`WindowPlacementService`)
- Мониторы: `EnumDisplayMonitors`, `MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST)`, `GetMonitorInfoW` (`MONITORINFOEXW` с `szDevice`, `rcMonitor`, `rcWork` и флагом `MONITORINFOF_PRIMARY`).
- Снятие геометрии:
  - `GetWindowPlacement(hwnd, ref placement)` — даёт `showCmd` (`SW_SHOWNORMAL`, `SW_SHOWMAXIMIZED`, `SW_SHOWMINIMIZED`) и `rcNormalPosition` (координаты в нормальном состоянии, даже если окно сейчас максимизировано).
  - Координаты сохраняются в **относительном виде** (`workAreaRelativeBounds`: `x, y, width, height` в диапазоне `0..1` относительно `rcWork` монитора), а также исходные пиксельные координаты/разрешение монитора для диагностики.
- Восстановление геометрии:
  1. Найти целевой монитор по `monitorDeviceName` (или по индексу/геометрии). Если монитор отключён — выбрать основной монитор (`MONITORINFOF_PRIMARY`).
  2. Пересчитать `workAreaRelativeBounds` в `rcWork` выбранного монитора и ограничить (clamp) координаты так, чтобы окно не оказалось за пределами видимой рабочей области.
  3. Если окно было свёрнуто (`SW_SHOWMINIMIZED`) или должно стать нормальным/максимизированным — сначала применить нормальные координаты через `SetWindowPlacement` (или `SetWindowPos` с `SWP_NOZORDER | SWP_NOACTIVATE`), затем выставить состояние через `ShowWindow` (`SW_SHOWNORMAL` / `SW_SHOWMAXIMIZED`).

### 2.4. Ограничения и риски Win32
- **UIPI / UAC:** обычный процесс не может перемещать или изменять окна процессов, запущенных от администратора. Это системное ограничение Windows, обходить его запрещено.
- **UWP / Store-приложения:** хостятся внутри `ApplicationFrameHost.exe`; при захвате необходимо учитывать реальный заголовок/идентификатор или честно предупреждать о возможных ограничениях повторного запуска.
- **Игры в эксклюзивном fullscreen:** не поддерживаются в MVP (согласно `SPEC.md`).
- **Виртуальные рабочие столы:** в MVP не восстанавливаются; cloaked-окна с других рабочих столов отфильтровываются при снимке.

---

## 3. Запуск EXE, BAT и HTTP/HTTPS URL

### 3.1. Запуск `.exe` (`ProcessLaunchService`)
- Используется `ProcessStartInfo` с `UseShellExecute = false`.
- Поля модели: `path`, `arguments`, `workingDirectory`, `delayAfterMs`, `launchIfMissing`.
- Если `workingDirectory` не задана, используется `Path.GetDirectoryName(path)`.
- Перед запуском проверяется `File.Exists(path)`.
- При `launchIfMissing = true` (по умолчанию) приложение не запускается повторно, если подходящий экземпляр/окно уже найдено на шаге сопоставления.
- Ярлыки `.lnk` при ручном добавлении разрешаются в целевой путь `.exe` (или при невозможности — отклоняются с понятной ошибкой).

### 3.2. Запуск `.bat` (`ProcessLaunchService`)
- **Критическая особенность `cmd.exe`:** `cmd.exe` не использует стандартный парсер `CommandLineToArgvW`. При использовании ключа `/s` (`cmd.exe /d /s /c ...`) `cmd.exe` удаляет ровно одну внешнюю пару кавычек `"` в начале и конце остатка командной строки.
- Использование `ProcessStartInfo.ArgumentList` для `cmd.exe /c` **неподходит**, так как .NET экранирует внутренние кавычки как `\"`, а `cmd.exe` не снимает обратный слэш.
- **Выбранный безопасный способ:**
  - `UseShellExecute = false`, `FileName = "cmd.exe"`.
  - `WorkingDirectory = !string.IsNullOrWhiteSpace(workingDirectory) ? workingDirectory : Path.GetDirectoryName(path)`.
  - Формирование `Arguments`:
    `"/d /s /c \"\"" + batPath + "\"" + (string.IsNullOrWhiteSpace(arguments) ? "" : " " + arguments) + "\""`
  - Ключ `/d` отключает AutoRun из реестра, `/s` гарантирует снятие только внешней пары кавычек, `/c` завершает `cmd.exe` после выполнения.
  - Пути с пробелами, кириллицей и специальными символами (`&`, `(`, `)`) внутри пары кавычек `"..."` обрабатываются `cmd.exe` корректно.
- BAT-скрипт выполняется при каждой активации пресета (если явно добавлен пользователем в `launchActions`). Ошибка запуска/ненайденный файл фиксируются в отчёте, не прерывая остальные действия.

### 3.3. Запуск URL (`UrlLaunchService`)
- **Валидация:** разрешаются только абсолютные URL со схемами `http` и `https` (`Uri.TryCreate(url, UriKind.Absolute, out var uri)` и проверка `uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps`). Любые другие схемы отклоняются.
- **Браузер по умолчанию (`browser = "default"`):**
  - `ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true }` (использует зарегистрированный системный обработчик HTTP/HTTPS Windows).
- **Явно выбранный браузер (`chrome`, `edge`, `firefox`):**
  - Обнаружение исполняемого файла через реестр Windows (без жёстко зашитого пути и без `cmd.exe`):
    1. `HKCU\SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\<exe>` и `HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\<exe>` (`chrome.exe`, `msedge.exe`, `firefox.exe`).
    2. Резервная проверка `SOFTWARE\Clients\StartMenuInternet\<BrowserKey>\shell\open\command` (с извлечением пути к `.exe`).
    3. Обязательная проверка `File.Exists(exePath)`.
  - Проверено локально на текущей системе: `App Paths` корректно возвращает пути для установленных `chrome.exe` и `msedge.exe`, а для отсутствующего `firefox.exe` ключ отсутствует.
  - Если выбранный браузер не найден — возвращается явная ошибка только этого действия; **молчаливый fallback на другой браузер запрещён**.
  - Запуск: `ProcessStartInfo` с `UseShellExecute = false`, `FileName = exePath`, `ArgumentList = { uri.AbsoluteUri }`. `WorkingDirectory` для URL не применяется.
- **Сопоставление окна браузера после открытия URL:**
  - Если браузер уже запущен, новый процесс часто передаёт URL существующему экземпляру и сразу завершается, открывая вкладку в уже открытом окне.
  - Последовательность активации **не ждёт** полной загрузки веб-страницы и не пытается управлять вкладками/сессией.
  - Для восстановления геометрии `WindowIdentityMatcher` ищет окно по сохранённой записи в `windows` (связанной через `launchActionId` или `executablePath`/`processName` браузера). Если открыто несколько окон браузера и сопоставление неоднозначно — случайное окно не перемещается.

### 3.4. Задержки и ожидание окон (`ActivationCoordinator`)
- `delayAfterMs` — асинхронная пауза (`await Task.Delay(delayAfterMs, ct)`) после старта действия перед переходом к следующему действию списка. Это **не** ожидание завершения EXE/BAT или загрузки URL.
- Ожидание появления окон после выполнения `launchActions` выполняется с ограниченным общим таймаутом (например, 10–15 секунд с периодическим опросом каждые ~250 мс) и поддержкой `CancellationToken` для отмены пользователем.
- Активация полностью асинхронна и не блокирует UI-поток WPF.

---

## 4. Интерфейс, трей и структура проекта

### 4.1. Интерфейс и трей
- **Single-instance:** именованный `Mutex` (`Local\DesktopPresets_SingleInstance`) + `EventWaitHandle` для показа быстрого селектора/окна при повторном запуске exe.
- **Трей (`TrayService`):** `System.Windows.Forms.NotifyIcon` (встроенная поддержка в WPF через `<UseWindowsForms>true</UseWindowsForms>` без сторонних NuGet-пакетов). Закрытие окна управления скрывает его в трей; завершение процесса — только по команде «Выход».
- **Быстрый селектор (`PresetSelector`):** компактное WPF-окно без системной рамки (`WindowStyle="None"`, `AllowsTransparency="True"`), до 6 крупных кнопок со скруглёнными углами и полупрозрачным фоном, плюс доступ к списку «Все пресеты».

### 4.2. Предлагаемая структура решения
```text
DesktopPresets.sln
└── src/
    └── DesktopPresets.App/
        ├── DesktopPresets.App.csproj   (net8.0-windows, UseWPF=true, UseWindowsForms=true)
        ├── app.manifest                (PerMonitorV2 DPI awareness)
        ├── App.xaml / App.xaml.cs      (AppHost: single-instance, жизненный цикл)
        ├── Models/                     (Preset, LaunchAction, WindowSpec, AppSettings, ActivationReport)
        ├── Services/
        │   ├── PresetRepository.cs     (JSON, атомарная запись, защита от повреждений)
        │   ├── LoggingService.cs       (локальный лог с ротацией)
        │   ├── StartupService.cs       (HKCU\...\Run + режим старта)
        │   ├── TrayService.cs          (NotifyIcon и меню трея)
        │   ├── ProcessLaunchService.cs (EXE и BAT)
        │   ├── UrlLaunchService.cs     (валидация HTTP/HTTPS, поиск браузеров, запуск)
        │   └── ActivationCoordinator.cs(оркестрация запуска, задержек, ожидания и отчёта)
        ├── Win32/
        │   ├── NativeMethods.cs        (P/Invoke объявления)
        │   ├── MonitorService.cs       (EnumDisplayMonitors, GetMonitorInfo)
        │   ├── WindowDiscovery.cs      (EnumWindows, фильтрация, DWMWA_CLOAKED)
        │   ├── WindowIdentityMatcher.cs(сопоставление окон)
        │   └── WindowPlacementService.cs(сохранение и восстановление геометрии)
        └── Views/
            ├── QuickSelectorWindow.xaml
            ├── MainWindow.xaml         (управление пресетами и «Все пресеты»)
            ├── SnapshotWizardWindow.xaml
            └── SettingsWindow.xaml
```

---

## 5. Модель данных и хранение

### 5.1. Расположение и надёжность (`PresetRepository`)
- Корневой каталог данных: `%LocalAppData%\DesktopPresets\`
  - `presets\<preset-guid>.json` — отдельный файл на каждый пресет (изолирует риск повреждения при записи одного пресета).
  - `settings.json` — настройки приложения (режим автозапуска, пресет по умолчанию, порядок/список до 6 пресетов в быстром селекторе).
  - `logs\app.log` — локальный журнал с ограничением размера (без содержимого окон и личных данных).
- **Атомарная запись:** запись во временный файл `<name>.tmp`, сброс буферов на диск, затем замена целевого файла через `File.Replace` (с созданием `.bak`) или `File.Move(..., overwrite: true)` при первичном создании.
- **Защита от повреждений:** при ошибке десериализации JSON повреждённый файл не перезаписывается молча, а копируется/переименовывается в `*.corrupted.<timestamp>` с понятным сообщением пользователю.

### 5.2. Уточнённая схема пресета (`schemaVersion: 1`)
```json
{
  "schemaVersion": 1,
  "id": "b7c4a1e2-...",
  "name": "Разработка",
  "isInQuickSelector": true,
  "quickSelectorOrder": 0,
  "launchActions": [
    {
      "id": "act-1",
      "kind": "exe",
      "path": "C:\\Tools\\Editor\\Editor.exe",
      "arguments": "",
      "workingDirectory": "C:\\Projects",
      "delayAfterMs": 1200,
      "launchIfMissing": true
    },
    {
      "id": "act-2",
      "kind": "bat",
      "path": "C:\\Scripts\\prepare-workspace.bat",
      "arguments": "--profile dev",
      "workingDirectory": "C:\\Scripts",
      "delayAfterMs": 2000
    },
    {
      "id": "act-3",
      "kind": "url",
      "name": "Документация",
      "url": "https://learn.microsoft.com/",
      "browser": "default",
      "delayAfterMs": 1000
    }
  ],
  "windows": [
    {
      "id": "win-1",
      "displayName": "Editor — Project",
      "launchActionId": "act-1",
      "executablePath": "C:\\Tools\\Editor\\Editor.exe",
      "processName": "Editor",
      "className": "Chrome_WidgetWin_1",
      "titleHint": "Project",
      "monitorDeviceName": "\\\\.\\DISPLAY1",
      "workAreaRelativeBounds": { "x": 0.02, "y": 0.03, "width": 0.58, "height": 0.90 },
      "showState": "normal",
      "autoLaunchIfMissing": true
    }
  ]
}
```

### 5.3. Автозапуск с Windows (`StartupService`)
- Запись в `HKCU\SOFTWARE\Microsoft\Windows\CurrentVersion\Run` (значение `DesktopPresets` -> путь к `.exe` с аргументом `--autostart`). Не требует прав администратора.
- По умолчанию автозапуск **выключен**.
- При включении автозапуска поддерживаются три режима (из `settings.json`):
  1. Показать быстрый селектор (режим по умолчанию при включении автозапуска).
  2. Автоматически запустить выбранный пресет по умолчанию.
  3. Ничего не делать (остаться в трее).
