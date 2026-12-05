@echo off
setlocal
title Kirov Cartographer - Build
cd /d "%~dp0"

where dotnet >nul 2>nul
if errorlevel 1 (
    echo [X] The .NET SDK was not found.
    echo     Install the .NET 10 SDK from https://dotnet.microsoft.com/download/dotnet/10.0 and run this again.
    pause
    exit /b 1
)

dotnet --list-sdks | findstr /r "^1[0-9]\." >nul
if errorlevel 1 (
    echo [X] .NET 10 SDK or newer is required. Installed SDKs:
    dotnet --list-sdks
    pause
    exit /b 1
)

echo [1/4] Building...
dotnet build KirovCartographer.sln -c Release > build.log 2>&1
if errorlevel 1 goto :fail

echo [2/4] Running the quick tests (test.bat runs all of them)...
set "KC_SKIP_GAME_TESTS=1"
dotnet run --project tests\KirovCartographer.Tests -c Release --no-build >> build.log 2>&1
if errorlevel 1 (
    echo [!] Some tests failed - see build.log. Building the app anyway.
)

echo [3/4] Publishing the app to dist\ ...
dotnet publish src\KirovCartographer.App\KirovCartographer.App.csproj -c Release -r win-x64 --self-contained false -o dist >> build.log 2>&1
if errorlevel 1 goto :fail

echo [4/4] Publishing the command-line tool to dist\ ...
dotnet publish src\KirovCartographer.Cli\KirovCartographer.Cli.csproj -c Release -r win-x64 --self-contained false -o dist >> build.log 2>&1
if errorlevel 1 goto :fail

echo.
echo [OK] Built: dist\KirovCartographer.exe   (double-click start.bat to run it)
pause
exit /b 0

:fail
echo.
echo [X] Build failed. The details are in build.log (Claude can read it from this folder).
type build.log | findstr /i /c:"error"
pause
exit /b 1
