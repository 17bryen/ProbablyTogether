@echo off
rem Stops every test-rig game instance of every checkout (frees the Steam Play button).
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0rig.ps1" stopall
pause
