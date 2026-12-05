@echo off
cd /d "%~dp0"
if not exist "dist\KirovCartographer.exe" (
    echo First run: building Kirov Cartographer...
    call build.bat
    if not exist "dist\KirovCartographer.exe" exit /b 1
)
start "" "dist\KirovCartographer.exe"
