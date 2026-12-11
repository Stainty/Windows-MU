<p align="center">
  <img src="assets/mu-logo.png" width="120" height="120" alt="Windows-MU Logo" />
  &nbsp;&nbsp;
  <img src="src/DesktopPresets.App/Assets/icon.png" width="112" height="112" alt="DesktopPresets Logo" />
  <h1 align="center">Windows-MU · DesktopPresets</h1>
  <p align="center"><b>Сохранение и мгновенное восстановление рабочих пространств, программ и позиций окон для Windows 10/11</b></p>
</p>

<p align="center">
  <a href="https://github.com/Stainty/Windows-MU/tree/clipboard-vault">📋 ClipboardVault</a> &nbsp;|&nbsp;
  <b>👉 Ветка: <code>desktop-presets</code></b> &nbsp;|&nbsp;
  <a href="https://github.com/Stainty/Windows-MU/tree/fast-folders">📁 FastFolders</a> &nbsp;|&nbsp;
  <a href="https://github.com/Stainty/Windows-MU/tree/hide-tray">👁️ HideTray</a> &nbsp;|&nbsp;
  <a href="https://github.com/Stainty/Windows-MU/releases">📦 Общие релизы</a>
</p>

---

## 🧩 О репозитории Windows-MU (4 проекта в 4 ветках)

**Windows-MU** — коллекция из **4 независимых микроутилит для Windows 10/11**, каждая из которых живёт в отдельной ветке этого репозитория, а готовые сборки публикуются в общих [Releases](https://github.com/Stainty/Windows-MU/releases):

| Утилита | Ветка | Назначение |
| :--- | :--- | :--- |
| **📋 ClipboardVault** | [`clipboard-vault`](https://github.com/Stainty/Windows-MU/tree/clipboard-vault) | Зашифрованный буфер обмена с ручным сохранением текста и файлов, историей и быстрой вставкой. |
| **🪟 DesktopPresets** *(вы здесь)* | [`desktop-presets`](https://github.com/Stainty/Windows-MU/tree/desktop-presets) | Сохранение и восстановление рабочих пространств (запуск программ/URL + позиции окон на мониторах). |
| **📁 FastFolders** | [`fast-folders`](https://github.com/Stainty/Windows-MU/tree/fast-folders) | Контейнеры `.ffolder` на рабочем столе с живыми миниатюрами 2×2 и всплывающей панелью по наведению. |
| **👁️ HideTray** | [`hide-tray`](https://github.com/Stainty/Windows-MU/tree/hide-tray) | Мгновенное скрытие и возврат выбранных значков системного трея по клику или горячей клавише. |

---

## 💡 О программе DesktopPresets

**DesktopPresets** позволяет в один клик развернуть нужное рабочее пространство (Работа, Игры, Стрим, Монтаж): запустить выбранные приложения, скрипты и URL-вкладки, а затем точно расставить окна по своим мониторам с учётом `PerMonitorV2` DPI и состояния окон (обычное, развёрнутое, свёрнутое).

### ✨ Главные возможности
* **Снимок текущего рабочего стола:** мастер сканирует открытые окна, их мониторы, размеры и пути к `.exe`/ярлыкам `.lnk`.
* **Гибкий запуск действий (`EXE` / `BAT` / `URL`):**
  * Запуск программ с аргументами, рабочей директорией и задержками между шагами.
  * Проверка уже запущенных процессов (включая лаунчеры вроде `steam.exe` и свёрнутые в трей приложения), чтобы не плодить дубликаты.
  * Открытие ссылок в браузере по умолчанию или выбранном Chrome / Edge / Firefox.
* **Быстрый селектор (`QuickSelector`):** всплывающее окно с карточками до 9 пресетов и запуском клавишами `1–9` или глобальными хоткеями (`Ctrl + Alt + F1..F12`).
* **Мультимонитор и DPI:** точное восстановление координат с компенсацией невидимых DWM-рамок и смещения панели задач.
* **Автозапуск и быстрый старт:** поддержка Планировщика заданий Windows (без лишней задержки при входе в систему) и автоактивация пресета по умолчанию.

---

## 🚀 Установка

1. Перейдите в раздел [Releases](https://github.com/Stainty/Windows-MU/releases) и скачайте **DesktopPresets-Setup.exe** (или портативный архив).
2. Запустите установщик (требуется **.NET 8 Desktop Runtime**) — он установит программу в `%LocalAppData%\Programs\DesktopPresets`, создаст ярлыки и зарегистрирует деинсталлятор в «Приложения и возможности».
3. Нажмите **«Создать из рабочего стола»**, отметьте нужные окна и сохраните пресет.

---

## 🛠️ Сборка из исходников

Требуется **.NET 8 SDK** (Windows 10/11 x64):

```powershell
git clone -b desktop-presets --single-branch https://github.com/Stainty/Windows-MU.git
cd Windows-MU

# Сборка решения (App + Setup)
dotnet build DesktopPresets.sln -c Release

# Публикация основного приложения
dotnet publish src/DesktopPresets.App/DesktopPresets.App.csproj -c Release -r win-x64 --no-self-contained -o publish/DesktopPresets-win-x64-fast
```

---

## 📄 Лицензия
Проект распространяется под лицензией [MIT](LICENSE).
