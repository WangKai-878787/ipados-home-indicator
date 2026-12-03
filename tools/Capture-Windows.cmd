@echo off
echo Capturing all windows + screenshot, please wait...
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0Capture-Windows.ps1" -All
echo.
echo Saved to Desktop: windows-<time>.txt and windows-<time>.png
echo Please send both files to the developer.
pause
