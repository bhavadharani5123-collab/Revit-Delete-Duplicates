@echo off
setlocal
cd /d "%~dp0"

echo Starting Delete Duplicates Uninstaller...
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0Install.ps1" -Uninstall %*

echo.
pause
