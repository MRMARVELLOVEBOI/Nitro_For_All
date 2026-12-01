# Nitro For All — Universal NitroSense 5.2.84 Installer

A universal, single-file installer and hardware compatibility layer for **Acer NitroSense 5.2.84** that works across **all Acer laptops** (Nitro, Predator, Aspire, Swift, TravelMate) as well as **other PC brands** (ASUS, HP, Lenovo, Dell, MSI, Gigabyte, custom desktops).

---

## Features

- **Single-File Release (`Nitro_For_All.exe`)**: Self-extracting standalone executable — no external ZIP extraction required.
- **Universal Model Whitelist Bypass**: Automatically configures `skipCheck=1` and `devMode=1` in the Windows Registry while preserving the real BIOS `SystemProductName` so `AuthV2` handshakes stay in sync.
- **Dynamic Hardware Auto-Detection**: Reads the target PC's `SystemManufacturer`, `SystemProductName`, CPU, and PCI GPU IDs (`VEN_10DE` / `VEN_1002` / `VEN_8086`) at runtime.
- **Dynamic Profile Generation**: Automatically generates `<SystemProductName>.ini` and `<SystemProductName>.json` for any laptop or desktop.
- **Battery & Diagnostic Fix**: Automatically deploys and starts `AcerDIAgentSvis`, `AcerCCAgentSvis`, and `AcerQAAgentSvis` to prevent the `[1/2] Battery Checking... 0%` freeze.
- **Virtual ACPI `165F` Binding**: Uses `devcon.exe` (`DEVCON=1`) and `pnputil.exe` to bind driver components on older Acer or non-Acer motherboards.
- **Built-in Uninstaller**: Cleanly removes services, MSI packages, and the UWP app from the same GUI.

---

## Download & Usage (GitHub Releases)

1. Go to the **Releases** tab and download **`Nitro_For_All.exe`**.
2. Double-click **`Nitro_For_All.exe`** (accept the Administrator UAC prompt).
3. Verify your detected System Brand, Model, CPU, and GPU at the top of the window.
4. Click **Install NitroSense**.
5. Once complete, click **Launch NitroSense** (a reboot is recommended on first-time setup).

---

## Building From Source

1. Place the extracted `NitroSense_Acer_5.2.84_W11x64` folder in the repository root.
2. Run PowerShell and execute:
   ```powershell
   .\Build_Release.ps1
   ```
3. This compiles `Installer.cs`, compresses the package, and outputs **`Nitro_For_All.exe`** ready for GitHub Releases.

---

## Repository Files

- `Installer.cs` — C# WinForms universal installer & self-extracting SFX engine.
- `Build_Release.ps1` — Builds `Setup-NitroSense.exe` and packs `Nitro_For_All.exe`.
- `Install_NitroSense_AN515.ps1` / `.bat` — Standalone PowerShell CLI installer.
- `Uninstall_NitroSense_AN515.bat` — Standalone CLI uninstaller.
