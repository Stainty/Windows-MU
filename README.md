<p align="center">
  <img src="assets/mu-logo.png" width="120" height="120" alt="Windows-MU Logo" />
  &nbsp;&nbsp;
  <img src="src/ClipboardVault.App/Assets/icon.png" width="112" height="112" alt="ClipboardVault Logo" />
  <h1 align="center">Windows-MU · ClipboardVault</h1>
  <p align="center"><b>Зашифрованное локальное хранилище истории буфера обмена (текст и файлы) для Windows 10/11</b></p>
</p>

<p align="center">
  <b>👉 Ветка: <code>clipboard-vault</code></b> &nbsp;|&nbsp;
  <a href="https://github.com/Stainty/Windows-MU/tree/desktop-presets">🪟 DesktopPresets</a> &nbsp;|&nbsp;
  <a href="https://github.com/Stainty/Windows-MU/tree/fast-folders">📁 FastFolders</a> &nbsp;|&nbsp;
  <a href="https://github.com/Stainty/Windows-MU/tree/hide-tray">👁️ HideTray</a> &nbsp;|&nbsp;
  <a href="https://github.com/Stainty/Windows-MU/releases">📦 Общие релизы</a>
</p>

---

## 🧩 О репозитории Windows-MU (4 проекта в 4 ветках)

**Windows-MU** — коллекция из **4 независимых микроутилит для Windows 10/11**, каждая из которых живёт в отдельной ветке этого репозитория, а готовые сборки публикуются в общих [Releases](https://github.com/Stainty/Windows-MU/releases):

| Утилита | Ветка | Назначение |
| :--- | :--- | :--- |
| **📋 ClipboardVault** *(вы здесь)* | [`clipboard-vault`](https://github.com/Stainty/Windows-MU/tree/clipboard-vault) | Зашифрованный буфер обмена с ручным сохранением текста и файлов, историей и быстрой вставкой. |
| **🪟 DesktopPresets** | [`desktop-presets`](https://github.com/Stainty/Windows-MU/tree/desktop-presets) | Сохранение и восстановление рабочих пространств (запуск программ/URL + позиции окон на мониторах). |
| **📁 FastFolders** | [`fast-folders`](https://github.com/Stainty/Windows-MU/tree/fast-folders) | Контейнеры `.ffolder` на рабочем столе с живыми миниатюрами 2×2 и всплывающей панелью по наведению. |
| **👁️ HideTray** | [`hide-tray`](https://github.com/Stainty/Windows-MU/tree/hide-tray) | Мгновенное скрытие и возврат выбранных значков системного трея по клику или горячей клавише. |

---

## 💡 О программе ClipboardVault

**ClipboardVault** — компактная утилита для Windows, которая **только по вашей команде** сохраняет выделенный текст или скопированные файлы в постоянную зашифрованную историю и позволяет вставить любую запись обратно в активное окно.

### 🛡️ Безопасность и сохранность данных
* **Шифрование AEAD (AES-256-GCM):** каждая запись и манифест `manifest.enc` шифруются отдельным ключом с проверкой целостности.
* **Два режима защиты ключа:**
  * **Пароль (Argon2id):** ключ хранилища защищён мастер-паролем; при потере пароля данные можно только полностью сбросить.
  * **Windows DPAPI:** привязка к текущей учётной записи Windows без ввода пароля при каждом запуске.
* **Никакой фоновой слежки:** утилита не перехватывает каждый ваш `Ctrl+C` — сохранение срабатывает только по вашей горячей клавише.
* **Умная квота по объёму:** при нехватке места автоматически удаляются только самые старые незакреплённые записи; закреплённые не удаляются.

---

## ⚡ Горячие клавиши и возможности

Все сочетания клавиш и кнопок мыши (включая `СКМ`, `Mouse4`/`Mouse5`) настраиваются в окне **Настроек**:

| Действие | По умолчанию | Описание |
| :--- | :--- | :--- |
| **Сохранить в хранилище** | `Alt + C` | Копирует выделение (или текущий буфер) и шифрует текст/группу файлов. |
| **Вставить последнюю запись** | `Alt + V` | Мгновенно вставляет последний сохранённый элемент в активное окно. |
| **Окно истории** | `Win + Alt + V` | Полноценный поиск (с расшифровкой текста), просмотр, редактирование и закрепление. |
| **Быстрый буфер у курсора** | `Ctrl + Alt + V` | Компактное всплывающее меню с выбором клавишами `1–9` или стрелками. |

---

## 🚀 Установка

1. Перейдите в раздел [Releases](https://github.com/Stainty/Windows-MU/releases) и скачайте архив/установщик **ClipboardVault**.
2. Распакуйте и запустите `ClipboardVault.App.exe` (требуется **.NET 8 Desktop Runtime**).
3. При первом запуске выберите режим защиты (мастер-пароль или DPAPI) и при желании включите автозапуск в Настройках.

---

## 🛠️ Сборка из исходников

Требуется **.NET 8 SDK** (Windows 10/11 x64):

```powershell
git clone -b clipboard-vault --single-branch https://github.com/Stainty/Windows-MU.git
cd Windows-MU

# Сборка и запуск
dotnet build ClipboardVault.sln -c Release

# Публикация (framework-dependent, ReadyToRun)
dotnet publish src/ClipboardVault.App/ClipboardVault.App.csproj -c Release -r win-x64 --no-self-contained -o publish/ClipboardVault
```

---

## 📄 Лицензия
Проект распространяется под лицензией [MIT](LICENSE).
