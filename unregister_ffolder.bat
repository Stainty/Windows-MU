@echo off
echo Unregistering .ffolder from HKCU...
reg delete "HKCU\Software\Classes\.ffolder" /f
reg delete "HKCU\Software\Classes\FastFolders.Container" /f
reg delete "HKCU\Software\Classes\CLSID\{4F52B20A-685A-4FE4-BA05-4B4DB001FF01}" /f
echo Done.
pause
