@echo off
title NitroSense 5 Installer for AN515-47
setlocal enabledelayedexpansion
cd /d "%~dp0"

:: Check for Administrator privileges
net session >nul 2>&1
if %errorlevel% neq 0 (
    echo [!] Requesting Administrator privileges...
    powershell -NoProfile -Command "Start-Process cmd -ArgumentList '/c `\"%~f0`\"' -Verb RunAs"
    exit /b
)

echo Starting installation script...
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0Install_NitroSense_AN515.ps1"

echo.
echo Press any key to exit.
pause >nul
