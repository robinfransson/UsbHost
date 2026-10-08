@echo off
cd /d "%~dp0"
dotnet run --project ConsoleApp3.Tray
if errorlevel 1 pause
