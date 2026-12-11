<p align="center">
  <img src="assets/mu-logo.png" width="120" height="120" alt="Windows-MU Logo" />
  &nbsp;&nbsp;
  <img src="src/FastFolders.App/Assets/icon.png" width="112" height="112" alt="FastFolders Logo" />
  <h1 align="center">Windows-MU · FastFolders</h1>
  <p align="center"><b>Умные папки-контейнеры (.ffolder) на рабочем столе Windows 10/11 с живыми миниатюрами 2×2 и hover-панелью</b></p>
</p>

<p align="center">
  <a href="https://github.com/Stainty/Windows-MU/tree/clipboard-vault">📋 ClipboardVault</a> &nbsp;|&nbsp;
  <a href="https://github.com/Stainty/Windows-MU/tree/desktop-presets">🪟 DesktopPresets</a> &nbsp;|&nbsp;
  <b>👉 Ветка: <code>fast-folders</code></b> &nbsp;|&nbsp;
  <a href="https://github.com/Stainty/Windows-MU/tree/hide-tray">👁️ HideTray</a> &nbsp;|&nbsp;
  <a href="https://github.com/Stainty/Windows-MU/releases">📦 Общие релизы</a>
</p>

---

## 🧩 О репозитории Windows-MU (4 проекта в 4 ветках)

**Windows-MU** — коллекция из **4 независимых микроутилит для Windows 10/11**, каждая из которых живёт в отдельной ветке этого репозитория, а готовые сборки публикуются в общих [Releases](https://github.com/Stainty/Windows-MU/releases):

| Утилита | Ветка | Назначение |
| :--- | :--- | :--- |
| **📋 ClipboardVault** | [`clipboard-vault`](https://github.com/Stainty/Windows-MU/tree/clipboard-vault) | Зашифрованный буфер обмена с ручным сохранением текста и файлов, историей и быстрой вставкой. |
| **🪟 DesktopPresets** | [`desktop-presets`](https://github.com/Stainty/Windows-MU/tree/desktop-presets) | Сохранение и восстановление рабочих пространств (запуск программ/URL + позиции окон на мониторах). |
| **📁 FastFolders** *(вы здесь)* | [`fast-folders`](https://github.com/Stainty/Windows-MU/tree/fast-folders) | Контейнеры `.ffolder` на рабочем столе с живыми миниатюрами 2×2 и всплывающей панелью по наведению. |
| **👁️ HideTray** | [`hide-tray`](https://github.com/Stainty/Windows-MU/tree/hide-tray) | Мгновенное скрытие и возврат выбранных значков системного трея по клику или горячей клавише. |

---

## 💡 О программе FastFolders

**FastFolders** добавляет на рабочий стол Windows настоящие контейнеры `.ffolder` с живой сеткой из 4 миниатюр, которые раскрываются во всплывающую панель при наведении курсора — без создания лишних обычных папок и с надёжным хранением данных.

### ✨ Главные возможности
* **Интеграция в Проводник Windows:** создание через **ПКМ по Рабочему столу → Создать → FastFolder**, перетаскивание файлов прямо на значок (Shell `IDropTarget`) и динамические иконки (`IExtractIconW` / `IThumbnailProvider`).
* **Hover-панель по наведению:** плавное открытие рядом со значком (~300 мс) с учётом `PerMonitorV2` DPI и границ экрана; выбор открытия по двойному или одиночному клику.
* **Двусторонний Drag & Drop:**
  * Перетаскивание файлов, папок и ярлыков на значок или внутрь панели (`Ctrl + Drop` — копирование с сохранением оригинала).
  * Вытягивание элементов из панели обратно на рабочий стол/в Проводник.
  * Сортировка элементов перетаскиванием внутри сетки и навигация стрелками с клавиатуры.
* **Безопасное транзакционное хранилище:** база SQLite + журнал операций с откатом при сбоях, защита `.exe` (предложение создать ярлык) и удаление в Корзину Windows.

---

## 🚀 Установка и запуск

1. Перейдите в раздел [Releases](https://github.com/Stainty/Windows-MU/releases) и скачайте **FastFolders** (требуется **.NET 8 Desktop Runtime**).
2. Запустите `register.bat` (или `FastFolders.App.exe`) — приложение зарегистрирует тип файлов `.ffolder`, пункты контекстного меню и запустится в трее.
3. Для чистой разрегистрации используйте `unregister.bat` (ваша библиотека файлов в `Documents\FastFolders Library` при этом не удаляется).

---

## 🛠️ Сборка из исходников

Требуется **.NET 8 SDK** (Windows 10/11 x64):

```powershell
git clone -b fast-folders --single-branch https://github.com/Stainty/Windows-MU.git
cd Windows-MU

# Сборка решения (App + Core)
dotnet build FastFolders.sln -c Release

# Регистрация интеграции и запуск
.\register.bat
```

---

## 📄 Лицензия
Проект распространяется под лицензией [MIT](LICENSE).
