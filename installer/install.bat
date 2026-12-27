@echo off
rem Copies the review mod into the game's mods folder. Options: -Game "folder of the game"
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0install.ps1" %*
pause
