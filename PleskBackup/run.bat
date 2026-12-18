@echo off
cd /d "%~dp0"
dotnet build -c Release -o bin\app
if errorlevel 1 ( pause & exit /b )
start "" bin\app\PleskBackup.exe
