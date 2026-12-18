@echo off
cd /d "%~dp0"
dotnet run --project UsbWatcher.Tray
if errorlevel 1 pause
