# SOURCES.md — официальная документация Windows

Технические решения в `ARCHITECTURE.md` опираются на следующие материалы Microsoft:

1. **Extending Shortcut Menus / ShellNew**  
   https://learn.microsoft.com/en-us/windows/win32/shell/context  
   Описывает добавление типа файла в меню «Создать» через `ShellNew`, а также команды контекстного меню зарегистрированного типа файла.

2. **Creating Shell Extension Handlers**  
   https://learn.microsoft.com/en-us/windows/win32/shell/handlers  
   Описывает обработчики Shell для меню, значков, Drop Target и других интеграций. Microsoft отдельно предупреждает, что in-process COM handlers загружаются в Explorer и ошибка может повредить стабильность Explorer.

3. **IFolderView::GetItemPosition**  
   https://learn.microsoft.com/en-us/windows/win32/api/shobjidl_core/nf-shobjidl_core-ifolderview-getitemposition  
   Возвращает позицию элемента в представлении папки.

4. **OLE Drag and Drop**  
   https://learn.microsoft.com/en-us/windows/win32/com/drag-and-drop  
   Описывает `IDataObject`, `IDropSource`, `IDropTarget` и `DoDragDrop`.

5. **IFileOperation::SetOperationFlags**  
   https://learn.microsoft.com/en-us/windows/win32/api/shobjidl_core/nf-shobjidl_core-ifileoperation-setoperationflags  
   Описывает `FOFX_RECYCLEONDELETE`, который отправляет удаляемые объекты в Корзину Windows.

6. **Install .NET Framework on Windows 10**  
   https://learn.microsoft.com/en-us/dotnet/framework/install/on-windows-10  
   Описывает доступность .NET Framework 4.8/4.8.1 на версиях Windows 10.

7. **Install .NET on Windows**  
   https://learn.microsoft.com/en-us/dotnet/core/install/windows  
   Таблица поддержки современных версий .NET на Windows. Перед выбором современного .NET проверяй редакцию Windows 10: официальная поддержка ограничена LTSC/Enterprise.

Документация нужна для проверки конкретных API. Она не заменяет Stage 0: критические механики должны быть проверены на фактическом Windows 10 пользователя.
