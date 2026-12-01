<#
.SYNOPSIS
    Builds the single-file GitHub Release executable: Nitro_For_All.exe
.DESCRIPTION
    1. Compiles Installer.cs into a lightweight GUI stub executable.
    2. Compresses NitroSense_Acer_5.2.84_W11x64 into a ZIP payload (Fastest/Optimal).
    3. Appends the ZIP payload + 16-byte NITROSFX footer to create Nitro_For_All.exe.
#>

$ErrorActionPreference = "Stop"
$rootDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$pkgDir = Join-Path $rootDir "NitroSense_Acer_5.2.84_W11x64"
$csFile = Join-Path $rootDir "Installer.cs"
$icoFile = Join-Path $rootDir "app.ico"
$stubExe = Join-Path $rootDir "Setup-NitroSense.exe"
$tempZip = Join-Path $rootDir "NitroSense_Payload.zip"
$outExe = Join-Path $rootDir "Nitro_For_All.exe"
$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"

if (!(Test-Path $pkgDir)) {
    throw "Source package directory not found: $pkgDir"
}

Write-Host "[1/3] Compiling Installer.cs..." -ForegroundColor Cyan
$iconArg = if (Test-Path $icoFile) { "/win32icon:`"$icoFile`"" } else { "" }
& $csc /target:winexe /out:"$stubExe" `
    /r:System.Windows.Forms.dll `
    /r:System.Drawing.dll `
    /r:System.IO.Compression.dll `
    /r:System.IO.Compression.FileSystem.dll `
    $iconArg `
    "$csFile"

if ($LASTEXITCODE -ne 0) { throw "Compilation failed." }

Write-Host "[2/3] Compressing NitroSense_Acer_5.2.84_W11x64 (this may take 1-2 minutes)..." -ForegroundColor Cyan
if (Test-Path $tempZip) { Remove-Item $tempZip -Force }
Add-Type -AssemblyName System.IO.Compression.FileSystem
[System.IO.Compression.ZipFile]::CreateFromDirectory($pkgDir, $tempZip, [System.IO.Compression.CompressionLevel]::Fastest, $false)

Write-Host "[3/3] Packing Nitro_For_All.exe (Self-Extracting Universal Installer)..." -ForegroundColor Cyan
if (Test-Path $outExe) { Remove-Item $outExe -Force }

$stubBytes = [System.IO.File]::ReadAllBytes($stubExe)
$payloadOffset = [Int64]$stubBytes.Length

$outStream = [System.IO.File]::Create($outExe)
try {
    $outStream.Write($stubBytes, 0, $stubBytes.Length)

    $zipStream = [System.IO.File]::OpenRead($tempZip)
    try {
        $zipStream.CopyTo($outStream)
    } finally {
        $zipStream.Close()
    }

    # Write 16-byte footer: [Int64 payloadOffset][8-byte "NITROSFX"]
    $offsetBytes = [BitConverter]::GetBytes($payloadOffset)
    $magicBytes = [System.Text.Encoding]::ASCII.GetBytes("NITROSFX")
    $outStream.Write($offsetBytes, 0, 8)
    $outStream.Write($magicBytes, 0, 8)
} finally {
    $outStream.Close()
}

Remove-Item $tempZip -Force -ErrorAction SilentlyContinue

$finalInfo = Get-Item $outExe
Write-Host ("Done! Built {0} ({1:N2} MB)" -f $finalInfo.FullName, ($finalInfo.Length / 1MB)) -ForegroundColor Green
