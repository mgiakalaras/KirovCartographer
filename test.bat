@echo off
setlocal
title Kirov Cartographer - Tests
cd /d "%~dp0"
rem Tests that read the game's files use KC_GAME_DIR, or else the game folder saved in the app's Settings.
dotnet run --project tests\KirovCartographer.Tests -c Release
pause
