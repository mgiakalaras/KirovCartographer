@echo off
setlocal
title Kirov Cartographer - Release package
cd /d "%~dp0"

for /f "tokens=3 delims=<>" %%v in ('findstr /c:"<Version>" Directory.Build.props') do set "VER=%%v"
if not defined VER set "VER=dev"
set "OUT=release\KirovCartographer-%VER%"

echo Kirov Cartographer %VER% - building the release package
if exist "%OUT%" rmdir /s /q "%OUT%"
mkdir "%OUT%" 2>nul

echo [1/4] Tests...
dotnet run --project tests\KirovCartographer.Tests -c Release > release.log 2>&1
if errorlevel 1 ( echo [X] Tests failed - see release.log & pause & exit /b 1 )

echo [2/4] Portable app (one exe, no .NET install needed)...
dotnet publish src\KirovCartographer.App\KirovCartographer.App.csproj -c Release -r win-x64 --self-contained true ^
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none -o "%OUT%" >> release.log 2>&1
if errorlevel 1 goto :fail

echo [3/4] Command-line tool...
dotnet publish src\KirovCartographer.Cli\KirovCartographer.Cli.csproj -c Release -r win-x64 --self-contained true ^
    -p:PublishSingleFile=true -p:DebugType=none -o "%OUT%" >> release.log 2>&1
if errorlevel 1 goto :fail

copy /y README.md "%OUT%" >nul & copy /y NOTICE.md "%OUT%" >nul & copy /y LICENSE "%OUT%\LICENSE.txt" >nul
copy /y CHANGELOG.md "%OUT%" >nul & copy /y docs\USER-GUIDE.md "%OUT%" >nul

echo [4/4] Zip...
powershell -NoProfile -Command "Compress-Archive -Path '%OUT%\*' -DestinationPath 'release\KirovCartographer-%VER%-win-x64-portable.zip' -Force" >> release.log 2>&1
if errorlevel 1 goto :fail

where iscc >nul 2>nul
if not errorlevel 1 (
    echo Installer: Inno Setup found, building it...
    iscc /DMyVersion=%VER% installer\KirovCartographer.iss >> release.log 2>&1
)

echo.
echo [OK] release\KirovCartographer-%VER%-win-x64-portable.zip
if exist "release\KirovCartographer-%VER%-setup.exe" echo [OK] release\KirovCartographer-%VER%-setup.exe
pause
exit /b 0

:fail
echo [X] Failed - see release.log
pause
exit /b 1
