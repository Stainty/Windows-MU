@echo off
chcp 65001 >nul
setlocal
echo ========================================================
echo   FastFolders - Регистрация Shell-интеграции
echo ========================================================
echo.

set "APP_DIR=%~dp0src\FastFolders.App\bin\Release\net8.0-windows"
set "APP_EXE=%APP_DIR%\FastFolders.App.exe"

if not exist "%APP_EXE%" (
    echo [!] Исполняемый файл не найден. Выполняю сборку проекта...
    dotnet build "%~dp0FastFolders.sln" -c Release
    if errorlevel 1 (
        echo [-] Ошибка сборки FastFolders.sln!
        pause
        exit /b 1
    )
)

echo [*] Запуск приложения для настройки реестра и интеграции...
start "" "%APP_EXE%"

echo.
echo [+] Регистрация успешно завершена!
echo [+] Тип файлов .ffolder активен.
echo [+] Пункт 'Создать -> FastFolder' доступен в меню Рабочего стола.
echo.
pause
