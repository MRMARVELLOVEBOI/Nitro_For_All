@echo off
title NitroSense 5 Uninstaller
setlocal enabledelayedexpansion
cd /d "%~dp0"

net session >nul 2>&1
if %errorlevel% neq 0 (
    echo [!] Requesting Administrator privileges...
    powershell -NoProfile -Command "Start-Process cmd -ArgumentList '/c `\"%~f0`\"' -Verb RunAs"
    exit /b
)

powershell -NoProfile -ExecutionPolicy Bypass -Command "
Write-Host 'Stopping services and removing NitroSense 5...' -ForegroundColor Yellow
Stop-Process -Name 'NitroSense', 'AcerCentralService', 'AcerAgentService', 'AcerHardwareService', 'AcerLightingService', 'AcerService', 'SenseOverlay' -Force -ErrorAction SilentlyContinue
Get-AppxPackage -Name '*NitroSense*' | Remove-AppxPackage -ErrorAction SilentlyContinue
Get-AppxProvisionedPackage -Online | Where-Object { `$_.DisplayName -match 'NitroSense' } | Remove-AppxProvisionedPackage -Online -ErrorAction SilentlyContinue
Start-Process 'msiexec.exe' -ArgumentList '/x {97769754-A97D-49D3-A351-B138F3C94265} /qn /norestart' -Wait
Start-Process 'msiexec.exe' -ArgumentList '/x {FDB6E19C-3097-4455-B6E5-021E056856E5} /qn /norestart' -Wait
Write-Host 'NitroSense 5 uninstalled.' -ForegroundColor Green
"

echo.
echo Done. Press any key to exit.
pause >nul
