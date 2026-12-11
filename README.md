<p align="center">
  <img src="assets/mu-logo.png" width="120" height="120" alt="Windows-MU Logo" />
  &nbsp;&nbsp;
  <img src="HideTray/Assets/icon.png" width="112" height="112" alt="HideTray Logo" />
  <h1 align="center">Windows-MU · HideTray</h1>
  <p align="center"><b>Мгновенное скрытие и возврат выбранных значков системного трея Windows по клику или хоткею</b></p>
</p>

<p align="center">
  <a href="https://github.com/Stainty/Windows-MU/tree/clipboard-vault">📋 ClipboardVault</a> &nbsp;|&nbsp;
  <a href="https://github.com/Stainty/Windows-MU/tree/desktop-presets">🪟 DesktopPresets</a> &nbsp;|&nbsp;
  <a href="https://github.com/Stainty/Windows-MU/tree/fast-folders">📁 FastFolders</a> &nbsp;|&nbsp;
  <b>👉 Ветка: <code>hide-tray</code></b> &nbsp;|&nbsp;
  <a href="https://github.com/Stainty/Windows-MU/releases">📦 Общие релизы</a>
</p>

---

## 🧩 О репозитории Windows-MU (4 проекта в 4 ветках)

**Windows-MU** — коллекция из **4 независимых микроутилит для Windows 10/11**, каждая из которых живёт в отдельной ветке этого репозитория, а готовые сборки публикуются в общих [Releases](https://github.com/Stainty/Windows-MU/releases):

| Утилита | Ветка | Назначение |
| :--- | :--- | :--- |
| **📋 ClipboardVault** | [`clipboard-vault`](https://github.com/Stainty/Windows-MU/tree/clipboard-vault) | Зашифрованный буфер обмена с ручным сохранением текста и файлов, историей и быстрой вставкой. |
| **🪟 DesktopPresets** | [`desktop-presets`](https://github.com/Stainty/Windows-MU/tree/desktop-presets) | Сохранение и восстановление рабочих пространств (запуск программ/URL + позиции окон на мониторах). |
| **📁 FastFolders** | [`fast-folders`](https://github.com/Stainty/Windows-MU/tree/fast-folders) | Контейнеры `.ffolder` на рабочем столе с живыми миниатюрами 2×2 и всплывающей панелью по наведению. |
| **👁️ HideTray** *(вы здесь)* | [`hide-tray`](https://github.com/Stainty/Windows-MU/tree/hide-tray) | Мгновенное скрытие и возврат выбранных значков системного трея по клику или горячей клавише. |

---

## 💡 О программе HideTray

**HideTray** позволяет в одно нажатие убирать и возвращать выбранные иконки из системного трея Windows (как с основной панели, так и из всплывающего меню `^`), не закрывая сами фоновые программы.

### ✨ Главные возможности
* **Мгновенный Toggle:** нажатие глобального хоткея (`Ctrl + Shift + H` по умолчанию) или клик по иконке HideTray скрывает отмеченные приложения; повторное нажатие возвращает их на место.
* **Сканирование обеих панелей трея:** определяет процессы с несколькими иконками, защищает системные значки Windows от случайного скрытия и поддерживает поиск.
* **Автоскрытие новых запусков:** если скрытая программа перезапустилась позже, фоновый монитор скроет её снова.
* **Безопасный выход и восстановление:** скрытые значки автоматически возвращаются при выходе, завершении сеанса Windows, сбое или обновлении через установщик.
* **Установщик и автозапуск:** `HideTray.Setup` поддерживает быстрый запуск через Планировщик заданий, автозапуск в реестре и чистую деинсталляцию через «Приложения и возможности».

> **Примечание о совместимости:** управление значками работает через классический Win32 `ToolbarWindow32` (`explorer.exe`). На сборках Windows 11 22H2+ с полностью переработанным XAML-треем программа предупредит о недоступности классических панелей.

---

## 🚀 Установка

1. Перейдите в раздел [Releases](https://github.com/Stainty/Windows-MU/releases) и скачайте **Setup.exe** (или портативный архив **HideTray**).
2. Запустите установщик (требуется **.NET 8 Desktop Runtime**).
3. Отметьте нужные программы в списке и нажмите кнопку скрытия или назначьте свой хоткей.

---

## 🛠️ Сборка из исходников

Требуется **.NET 8 SDK** (Windows 10/11 x64):

```powershell
git clone -b hide-tray --single-branch https://github.com/Stainty/Windows-MU.git
cd Windows-MU

# Публикация основного приложения
dotnet publish HideTray/HideTray.csproj -c Release -r win-x64 --no-self-contained -o publish

# Перепаковка payload и сборка установщика Setup.exe
Compress-Archive -Path publish\* -DestinationPath HideTray.Setup\payload.zip -Force
dotnet publish HideTray.Setup/HideTray.Setup.csproj -c Release -r win-x64 --no-self-contained -p:PublishSingleFile=true -o publish-setup
```

---

## 📄 Лицензия
Проект распространяется под лицензией [MIT](LICENSE).
