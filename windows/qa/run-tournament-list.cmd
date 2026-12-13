@echo off
powershell -NoExit -NoProfile -STA -ExecutionPolicy Bypass -File "%~dp0tournament-list-wpf.ps1" -Native "%~dp0payload\Mantis.Desktop.exe" -Fixture "%~dp0reference.db"
