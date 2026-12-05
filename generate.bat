@echo off
setlocal
title Kirov Cartographer - Generate maps
cd /d "%~dp0"

rem ---- Your folders (change these if yours differ) ----
set "GAME=C:\Program Files (x86)\Steam\steamapps\common\Command & Conquer Red Alert II"
set "VERA_MAPS=%LOCALAPPDATA%\Programs\VERA20K\Maps"

set "EXE=dist\KirovCartographer.Cli.exe"
if not exist "%EXE%" (
    echo [!] %EXE% not found - running build.bat first...
    call build.bat
    if not exist "%EXE%" exit /b 1
)

set "OPTS="
if exist "%GAME%\ra2md.mix" set OPTS=--game "%GAME%" --out "%GAME%\Maps\Custom"
if exist "%VERA_MAPS%" set OPTS=%OPTS% --out "%VERA_MAPS%"
if not defined OPTS (
    echo [!] Game folders not found - writing to this folder, flat ground only.
    set OPTS=--out "%~dp0."
)

rem ---- Change these to make different maps (see: %EXE% --help) ----
"%EXE%" --players 4 --theater temperate --tournament %OPTS%
"%EXE%" --players 2 --theater snow --size 96x96 --mode navalwar %OPTS%
rem Re-create a friend's map from its code:
rem "%EXE%" --code KC1-4P-TEM-302189 %OPTS%

echo.
echo [OK] Done. Restart the CnCNet client (or VERA20k) and look for "Kirov Random" in Skirmish.
pause
