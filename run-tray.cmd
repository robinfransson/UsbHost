@echo off
cd /d "%~dp0"
dotnet run --project UsbGuard.Tray
if errorlevel 1 pause
