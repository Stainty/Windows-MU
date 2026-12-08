@echo off
chcp 65001 >nul
setlocal
echo ========================================================
echo   FastFolders - Удаление Shell-интеграции и отключение
echo ========================================================
echo.

echo [*] Завершение процесса FastFolders.App...
taskkill /f /im FastFolders.App.exe 2>nul

echo [*] Удаление ассоциаций и интеграции из реестра HKCU...
reg delete "HKCU\Software\Classes\.ffolder" /f 2>nul
reg delete "HKCU\Software\Classes\FastFolders.Container" /f 2>nul
reg delete "HKCU\Software\Classes\CLSID\{4F52B20A-685A-4FE4-BA05-4B4DB001FF01}" /f 2>nul
reg delete "HKCU\Software\Microsoft\Windows\CurrentVersion\Shell Extensions\Approved" /v "{4F52B20A-685A-4FE4-BA05-4B4DB001FF01}" /f 2>nul
reg delete "HKCU\Software\Microsoft\Windows\CurrentVersion\Run" /v "FastFolders" /f 2>nul
schtasks /Delete /TN "FastFolders" /F 2>nul
reg delete "HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\FileExts\.ffolder" /f 2>nul
reg delete "HKCU\Software\Classes\SystemFileAssociations\.ffolder" /f 2>nul
reg delete "HKLM\Software\Classes\.ffolder" /f 2>nul
reg delete "HKLM\Software\Classes\FastFolders.Container" /f 2>nul
reg delete "HKLM\Software\Classes\CLSID\{4F52B20A-685A-4FE4-BA05-4B4DB001FF01}" /f 2>nul
reg delete "HKLM\Software\Microsoft\Windows\CurrentVersion\Shell Extensions\Approved" /v "{4F52B20A-685A-4FE4-BA05-4B4DB001FF01}" /f 2>nul

echo [*] Сброс кэша расширений Проводника...
powershell -NoProfile -Command "[System.Runtime.InteropServices.Marshal]::GetLastWin32Error(); Add-Type -TypeDefinition 'using System; using System.Runtime.InteropServices; public class ShellNotify { [DllImport(\"shell32.dll\")] public static extern void SHChangeNotify(int wEventId, int uFlags, IntPtr dwItem1, IntPtr dwItem2); }'; [ShellNotify]::SHChangeNotify(0x08000000, 0, [IntPtr]::Zero, [IntPtr]::Zero)" 2>nul

echo.
echo ========================================================
echo [+] FastFolders успешно отключен и разрегистрирован.
echo.
echo [ВАЖНО] Все ваши файлы в Библиотеке FastFolders:
echo         "%USERPROFILE%\Documents\FastFolders Library"
echo         полностью СОХРАНЕНЫ и НЕ были затронуты.
echo ========================================================
echo.
pause
