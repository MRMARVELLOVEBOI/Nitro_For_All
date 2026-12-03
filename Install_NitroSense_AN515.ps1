<#
.SYNOPSIS
    Universal Installer for NitroSense 5.2.84 (All Acer Models & Other Brands)
.DESCRIPTION
    1. Auto-detects SystemManufacturer, SystemProductName, and PCI GPUs from registry.
    2. Bypasses model check via XSense registry hooks (skipCheck=1, devMode=1).
    3. Dynamically generates <Model>.ini and <Model>.json profiles for the current machine.
    4. Provisions NitroSenseConfig.msi and Prerequisites.msi with DEVCON=1.
    5. Deploys AcerDIAgent, AcerCCAgent, and AcerQAAgent services.
    6. Binds hardware device nodes via devcon & registers all signed INF drivers.
    7. Provisions and registers UWP App & enables loopback exemption.
    8. Starts all telemetry services and resets performance counters.
#>

[CmdletBinding()]
param()

$isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $isAdmin) {
    Write-Host "[!] Error: Administrator privileges required. Please run as Administrator." -ForegroundColor Red
    pause
    exit 1
}

$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
if (Test-Path "$scriptDir\NitroSense_Acer_5.2.84_W11x64") {
    $pkgDir = "$scriptDir\NitroSense_Acer_5.2.84_W11x64"
} elseif (Test-Path "$scriptDir\Setup\NitroSenseConfig.msi") {
    $pkgDir = $scriptDir
} else {
    Write-Host "[!] Cannot find NitroSense_Acer_5.2.84_W11x64 directory." -ForegroundColor Red
    pause
    exit 1
}

# Detect System Hardware
$bios = Get-ItemProperty -Path "HKLM:\HARDWARE\DESCRIPTION\System\BIOS" -ErrorAction SilentlyContinue
$sysManufacturer = if ($bios.SystemManufacturer) { $bios.SystemManufacturer.Trim() } else { "Unknown" }
$sysModel = if ($bios.SystemProductName) { $bios.SystemProductName.Trim() } else { "Generic PC" }
$safeModel = $sysModel
foreach ($c in [System.IO.Path]::GetInvalidFileNameChars()) { $safeModel = $safeModel.Replace($c, '_') }

Write-Host "==========================================================" -ForegroundColor Cyan
Write-Host "   NitroSense 5.2.84 Universal Installer                  " -ForegroundColor Cyan
Write-Host "   Detected: $sysManufacturer - $sysModel                 " -ForegroundColor Cyan
Write-Host "==========================================================" -ForegroundColor Cyan
Write-Host ""

# Step 0: Stop existing processes
Write-Host "[0/8] Stopping any running background services..." -ForegroundColor Yellow
$procNames = @("NitroSense", "AcerCentralService", "AcerAgentService", "AcerHardwareService",
               "AcerLightingService", "AcerService", "AcerServiceWrapper", "AcerSysMonitorService",
               "AcerSystemCentralService", "AcerSysHardwareService", "AcerDIAgent", "AcerCCAgent",
               "AcerQAAgent", "SenseOverlay")
foreach ($p in $procNames) {
    Stop-Process -Name $p -Force -ErrorAction SilentlyContinue
}

# Step 1: Model verification bypass
Write-Host "[1/8] Applying Universal Model Whitelist Bypass (skipCheck=1, devMode=1)..." -ForegroundColor Yellow
$regTargets = @(
    "HKCU:\SOFTWARE\Acer\XSense",
    "HKCU:\SOFTWARE\WOW6432Node\Acer\XSense",
    "HKLM:\SOFTWARE\Acer\XSense",
    "HKLM:\SOFTWARE\WOW6432Node\Acer\XSense"
)
foreach ($rt in $regTargets) {
    if (!(Test-Path $rt)) {
        New-Item -Path $rt -Force -ErrorAction SilentlyContinue | Out-Null
    }
    Set-ItemProperty -Path $rt -Name "skipCheck" -Value "1" -Type String -Force -ErrorAction SilentlyContinue
    Set-ItemProperty -Path $rt -Name "devMode" -Value "1" -Type String -Force -ErrorAction SilentlyContinue
    Remove-ItemProperty -Path $rt -Name "FAKE_MODEL" -ErrorAction SilentlyContinue
}
Write-Host "  -> Model verification check bypassed." -ForegroundColor Green

# Step 2: Dynamic GPU & Model Profile
Write-Host "[2/8] Detecting GPUs and generating dynamic profile for '$sysModel'..." -ForegroundColor Yellow
$detectedIds = @()
$nvidiaIds = @()
Get-ChildItem "HKLM:\SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}" -ErrorAction SilentlyContinue | ForEach-Object {
    if ($_.PSChildName -ne "Properties") {
        $prop = Get-ItemProperty $_.PSPath -ErrorAction SilentlyContinue
        if ($prop.MatchingDeviceId) {
            $rawId = $prop.MatchingDeviceId.Trim().ToUpperInvariant()
            $revIdx = $rawId.IndexOf("&REV_")
            $cleanId = if ($revIdx -gt 0) { $rawId.Substring(0, $revIdx) } else { $rawId }
            if ($cleanId.StartsWith("PCI\")) {
                $detectedIds += $cleanId
                if ($cleanId -match "VEN_10DE") {
                    $nvidiaIds += $cleanId
                }
            }
        }
    }
}

$profileGpus = if ($nvidiaIds.Count -gt 0) { $nvidiaIds } else { $detectedIds }

$iniLines = @(
    "[OC_CPU]",
    "Count=0",
    "[PL_CPU]",
    "BIOSVersion=000",
    "[OC_GPU]",
    "Count=$($profileGpus.Count)"
)
for ($i = 0; $i -lt $profileGpus.Count; $i++) {
    $iniLines += "GPUName$($i + 1)=$($profileGpus[$i])"
}
$iniLines += ""
foreach ($gpuId in $profileGpus) {
    $iniLines += "[$gpuId]"
    $iniLines += "Quiet=0"
    $iniLines += "Default=0"
    $iniLines += "Performance=100"
    $iniLines += "RAM_Quiet=0"
    $iniLines += "RAM_Default=0"
    $iniLines += "RAM_Performance=200"
}
$iniContent = $iniLines -join "`r`n"

$iniTarget1 = "$pkgDir\AgentService\driver\x64\$safeModel.ini"
[System.IO.File]::WriteAllText($iniTarget1, $iniContent)

$oemDir = "C:\ProgramData\OEM\AcerAgentService"
if (!(Test-Path $oemDir)) { New-Item -ItemType Directory -Path $oemDir -Force | Out-Null }
$iniTarget2 = "$oemDir\$safeModel.ini"
[System.IO.File]::WriteAllText($iniTarget2, $iniContent)

$modelsDir = "C:\ProgramData\OEM\NitroSense\Models"
if (!(Test-Path $modelsDir)) { New-Item -ItemType Directory -Path $modelsDir -Force | Out-Null }
$modelJsonPath = "$modelsDir\$safeModel.json"
if (!(Test-Path $modelJsonPath)) {
    $defaultJson = @"
{
    "PreloadList": [
        "CareCenter.exe",
        "NVIDIA GeForce Experience.exe",
        "NVIDIA app.exe"
    ],
    "ACDCModeSet": true,
    "ModeSwitchKey": true,
    "DisplayPort": "full",
    "Lighting": {
        "keyboard": true,
        "lightbar": false,
        "logo": false,
        "lightbar_rear": false
    },
    "boot_animation_sound": false,
    "windowsMenuKey": false,
    "TrueHarmony": true
}
"@
    [System.IO.File]::WriteAllText($modelJsonPath, $defaultJson)
}
Write-Host "  -> Dynamic profile saved ($($profileGpus.Count) GPU(s) mapped)." -ForegroundColor Green

# Step 3: Base MSI
Write-Host "[3/8] Installing NitroSense Base Config..." -ForegroundColor Yellow
$msiConfig = "$pkgDir\Setup\NitroSenseConfig.msi"
Start-Process "msiexec.exe" -ArgumentList "/i `"$msiConfig`" /qn /norestart" -Wait -NoNewWindow
Write-Host "  -> Base config installed." -ForegroundColor Green

# Step 4: Prerequisites MSI
Write-Host "[4/8] Installing Prerequisites with DEVCON device emulation..." -ForegroundColor Yellow
$msiPrereq = "$pkgDir\Setup\Prerequisites.msi"
Start-Process "msiexec.exe" -ArgumentList "/i `"$msiPrereq`" SETUPBASEROOT=`"$pkgDir`" DEVCON=`"1`" ARM=`"0`" /qn /norestart" -Wait -NoNewWindow
Write-Host "  -> Prerequisites installed." -ForegroundColor Green

# Step 5: Deploy Battery Diagnostic Agent
Write-Host "[5/8] Deploying Battery & Diagnostic Agent Services..." -ForegroundColor Yellow
$sys32 = [Environment]::GetFolderPath([Environment+SpecialFolder]::System)

$isAcer = $sysManufacturer -match "Acer"
$agents = @(
    @{ Folder = "AcerDIAgent"; Exe = "AcerDIAgent.exe"; Service = "AcerDIAgentSvis"; Display = "Acer Device Information Agent" }
)
if ($isAcer) {
    $agents += @{ Folder = "AcerCCAgent"; Exe = "AcerCCAgent.exe"; Service = "AcerCCAgentSvis"; Display = "Acer Care Center Service" }
    $agents += @{ Folder = "AcerQAAgent"; Exe = "AcerQAAgent.exe"; Service = "AcerQAAgentSvis"; Display = "Acer Quick Access Service" }
} else {
    Start-Process "sc.exe" -ArgumentList "stop AcerCCAgentSvis" -Wait -NoNewWindow
    Start-Process "sc.exe" -ArgumentList "delete AcerCCAgentSvis" -Wait -NoNewWindow
    Start-Process "sc.exe" -ArgumentList "stop AcerQAAgentSvis" -Wait -NoNewWindow
    Start-Process "sc.exe" -ArgumentList "delete AcerQAAgentSvis" -Wait -NoNewWindow
}
foreach ($ag in $agents) {
    $src = "$pkgDir\$($ag.Folder)"
    if (Test-Path $src) {
        Copy-Item "$src\$($ag.Exe)" "$sys32\$($ag.Exe)" -Force -ErrorAction SilentlyContinue
        $sub = "$sys32\$($ag.Folder)"
        if (!(Test-Path $sub)) { New-Item -ItemType Directory -Path $sub -Force | Out-Null }
        Copy-Item "$src\*" "$sub\" -Force -Recurse -ErrorAction SilentlyContinue
        Start-Process "sc.exe" -ArgumentList "create $($ag.Service) binPath= `"$sys32\$($ag.Exe)`" start= auto DisplayName= `"$($ag.Display)`"" -Wait -NoNewWindow
        Start-Process "sc.exe" -ArgumentList "start $($ag.Service)" -Wait -NoNewWindow
    }
}
Write-Host "  -> Diagnostic & Battery services configured." -ForegroundColor Green

# Step 6: Bind Drivers
Write-Host "[6/8] Binding Hardware Device Nodes & Drivers..." -ForegroundColor Yellow
$devcon = "$pkgDir\AcerService\devcon.exe"
if (Test-Path $devcon) {
    & $devcon install "$pkgDir\AgentService\driver\PredatorServiceExtension.inf" "ACPI\VEN_1025&DEV_165F&SUBSYS_10021025" 2>&1 | Out-Null
    & $devcon install "$pkgDir\AgentService\driver\PredatorService.inf" "SWC\SWComp_AcerNBAgentServiceDriver" 2>&1 | Out-Null
    & $devcon install "$pkgDir\AcerService\driver\ext\AcerServiceExtension.inf" "ACPI\VEN_1025&DEV_165F&SUBSYS_10021025" 2>&1 | Out-Null
    & $devcon install "$pkgDir\AcerService\driver\swc\AcerServiceComponent.inf" "SWC\SWComp_AcerServiceComponent" 2>&1 | Out-Null
    & $devcon install "$pkgDir\AcerSystemMonitorService\SysMonitorServiceExtension.inf" "ACPI\VEN_1025&DEV_165F&SUBSYS_10011025" 2>&1 | Out-Null
    & $devcon install "$pkgDir\AcerSystemMonitorService\SysMonitorService.inf" "SWC\VEN_1025&DEV_165F&SWComp_AcerSysMonitorServiceDriver" 2>&1 | Out-Null
}

Get-ChildItem -Path $pkgDir -Filter "*.inf" -Recurse | Where-Object { $_.FullName -notmatch "\\ARM\\" } | ForEach-Object {
    Start-Process "pnputil.exe" -ArgumentList "/add-driver `"$($_.FullName)`" /install" -Wait -NoNewWindow
}
Start-Process "pnputil.exe" -ArgumentList "/scan-devices" -Wait -NoNewWindow
Write-Host "  -> Hardware nodes bound." -ForegroundColor Green

# Step 7: Register UWP App & Loopback
Write-Host "[7/8] Registering NitroSense UWP Application & Loopback..." -ForegroundColor Yellow
$appx = "$pkgDir\UWP\92086ed242014d8fadab04e6217e62b4.appx"
$xaml = "$pkgDir\UWP\Microsoft.UI.Xaml.2.8_8.2501.31001.0_x64__8wekyb3d8bbwe.appx"
$vclibs1 = "$pkgDir\UWP\Microsoft.VCLibs.140.00.UWPDesktop_14.0.33728.0_x64__8wekyb3d8bbwe.appx"
$vclibs2 = "$pkgDir\UWP\Microsoft.VCLibs.140.00_14.0.33519.0_x64__8wekyb3d8bbwe.appx"
$lic = "$pkgDir\UWP\92086ed242014d8fadab04e6217e62b4_License1.xml"

Start-Process "dism.exe" -ArgumentList "/Online /Add-ProvisionedAppxPackage /PackagePath:`"$appx`" /DependencyPackagePath:`"$xaml`",`"$vclibs1`",`"$vclibs2`" /LicensePath:`"$lic`"" -Wait -NoNewWindow

try {
    Add-AppxPackage -Path $appx -DependencyPath @($xaml, $vclibs1, $vclibs2) -ErrorAction SilentlyContinue
} catch {}

Start-Process "CheckNetIsolation.exe" -ArgumentList "LoopbackExempt -a -n=`"ULICTekInc.NitroSenseforNotebook_nt9dgb7efx6bt`"" -Wait -NoNewWindow
Write-Host "  -> UWP app registered and loopback enabled." -ForegroundColor Green

# Step 8: Start Services & lodctr
Write-Host "[8/8] Starting All Acer Telemetry Services..." -ForegroundColor Yellow
Start-Process "lodctr.exe" -ArgumentList "/R" -Wait -NoNewWindow

$allServices = @("AcerDIAgentSvis", "AcerCCAgentSvis", "AcerQAAgentSvis", "AASSvc",
                 "AcerLightingService", "AcerService", "AcerSystemMonitorService")
foreach ($s in $allServices) {
    Start-Process "sc.exe" -ArgumentList "config $s start= auto" -Wait -NoNewWindow
    Start-Process "sc.exe" -ArgumentList "start $s" -Wait -NoNewWindow
}

Write-Host ""
Write-Host "==========================================================" -ForegroundColor Green
Write-Host "   NitroSense 5.2.84 has been successfully installed!     " -ForegroundColor Green
Write-Host "==========================================================" -ForegroundColor Green
Write-Host "Press any key to launch NitroSense..." -ForegroundColor Cyan
$null = $Host.UI.RawUI.ReadKey("NoEcho,IncludeKeyDown")

Start-Process "explorer.exe" "shell:AppsFolder\ULICTekInc.NitroSenseforNotebook_nt9dgb7efx6bt!App"
