🇬🇧 **English** | 🇹🇷 [Türkçe](README.tr.md)

<p align="center">
  <img src="assets/logo.png" width="96" alt="Katana Power Toggle Logo" />
</p>

<h1 align="center">Katana Power Toggle</h1>

<p align="center">
  Lightweight, zero-dependency Windows utility for NVIDIA Optimus gaming laptops (built &amp; tested on MSI Katana GF66) to switch cleanly between Battery and AC power modes without touching screen brightness.
</p>

<p align="center">
  <a href="LICENSE"><img src="https://img.shields.io/badge/License-MIT-blue.svg" alt="MIT License" /></a>
  <img src="https://img.shields.io/badge/Platform-Windows%2010%2F11%20x64-0078D6?logo=windows&logoColor=white" alt="Windows 10/11 x64" />
  <img src="https://img.shields.io/badge/.NET%20Framework-4.x-512BD4?logo=dotnet&logoColor=white" alt=".NET Framework 4.x" />
  <img src="https://img.shields.io/badge/Dependencies-Zero-success" alt="Zero Dependencies" />
  <img src="https://img.shields.io/badge/Tests-SelfTest%20Passing-brightgreen" alt="SelfTest Passing" />
</p>

---

## Architecture

```mermaid
flowchart LR
    UI["MainForm / System Tray / AutoSwitchCoordinator"] --> Display["DisplayManager (Win32 EnumDisplaySettings / ChangeDisplaySettingsEx)"]
    UI --> GPU["GpuManager (cfgmgr32.dll + pnputil.exe + Windows Services)"]
    UI --> Proc["ProcessManager (WMI Process Tree + Explorer COM ShellExecute + UWP AUMID)"]
    Proc --> Sess["SessionStore (closed_apps_session.json + katana_power.log)"]
    UI --> Tel["PowerTelemetry (WMI BatteryStatus / Voltage + D0/D3/Disabled State)"]
```

---

## Features

- **Two-Button Mode Switcher & Session Relaunch:**
  - **ŞARJ ALETİ YOK (Battery Mode):** Switches display refresh rate to the configured battery rate (default `60 Hz`), disables the NVIDIA dGPU via Device Manager (`pnputil`), pauses auto-respawning helper services (`NvContainerLocalSystem`, `MSI_Companion_Service`), records closed user apps to `closed_apps_session.json` + `katana_power.log`, and closes heavy background apps (attempting graceful window close for Chrome first).
  - **ŞARJ ALETİ VAR (AC Mode):** Restores display refresh rate to the configured AC rate (default `144 Hz`), re-enables the NVIDIA dGPU, restarts paused services, and relaunches all logged closed apps (plus any configured defaults) **unelevated** via Explorer COM (`IShellDispatch2.ShellExecute`), including Microsoft Store/UWP apps resolved via `GetApplicationUserModelId` (`shell:AppsFolder\<AUMID>`).
- **Dynamic Hardware Detection:** Auto-detects your NVIDIA discrete GPU (`PCI\VEN_10DE*`) and displays its live short model label alongside your configured `BatteryRefreshRate` / `AcRefreshRate`.
- **Optional Auto Mode (`Otomatik Mod`):**
  - Toggleable switch at the top of the window and in the System Tray menu (`NotifyIcon`).
  - Monitors AC plug/unplug events (`SystemEvents.PowerModeChanged` + WMI polling) with a configurable **2-second debounce** so brief cable flickers are ignored.
  - Persists preference in `config.json`.
- **Brightness Untouched:** Never modifies screen brightness (`WmiMonitorBrightness`).
- **Process Tree Protection:** Protects configured critical processes (`ProtectedProcesses`) and the full descendant process tree of protected ancestors (`ProtectedAncestors`, such as IDE/agent processes and their child language servers).
- **Non-Waking GPU & 2-Row Live Telemetry:** Reads live battery %, **voltage (`V`)**, Watt draw (`↑/↓ W`), remaining/full capacity (`Wh`), battery health / estimated remaining time, refresh rate, queued relaunch app count, and dGPU power state (`D0` / `D3` / `Disabled`) directly via `cfgmgr32.dll` (`DEVPKEY_Device_PowerData`) and WMI without waking the NVIDIA GPU via `nvidia-smi`.
- **Zero External Dependencies:** Pure GDI+ `.NET Framework 4.x` WinForms (~233 KB standalone `.exe`, ~10–15 MB RAM, zero GPU acceleration overhead).

---

## Requirements

- **Windows 10 / 11 (x64)**
- Built-in **`.NET Framework 4.x`** (`C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe`)
- Administrator privileges via standard UAC prompt (`app.manifest` → `requireAdministrator`) for `pnputil` and Windows service control

---

## Build & Test

Run from PowerShell inside the repository root:

```powershell
# Optional: regenerate PNG & multi-resolution ICO from scripts\make-icon.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\make-icon.ps1

# Compile KatanaPowerToggle.exe and tests\SelfTest.exe
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1

# Run automated verification suite
.\tests\SelfTest.exe
```

---

## Configuration (`config.json`)

On first launch, `KatanaPowerToggle.exe` creates `config.json` next to the executable (ignored by git). You can also copy `config.example.json` to `config.json` and customize:

| Key | Description |
| :--- | :--- |
| `BatteryRefreshRate` / `AcRefreshRate` | Target display refresh rates for Battery and AC modes (defaults: `60` / `144`). |
| `AutoSwitchEnabled` / `AutoSwitchDebounceSeconds` | Auto Mode state on startup and debounce delay in seconds (defaults: `false` / `2`). |
| `GpuInstanceId` | Leave `""` to auto-detect the first NVIDIA `PCI\VEN_10DE*` display adapter, or specify an explicit PnP Instance ID. |
| `ServicesToPauseOnBattery` | Windows services to stop on battery and restart on AC. |
| `KillProcesses` & `KillPythonScriptsMatching` | Background apps and Python script command-line patterns to stop on battery. |
| `SkipAutoRelaunchProcesses` | Helper/service-respawned processes excluded from `closed_apps_session.json` auto-relaunch. |
| `ProtectedProcesses` & `ProtectedAncestors` | Processes (and full descendant trees) that will never be terminated. |
| `AppsToRelaunchOnAc` | Additional applications to always ensure are running when switching back to AC mode (merged with `closed_apps_session.json`). |

### Runtime Local Files (Gitignored)
When running, `KatanaPowerToggle.exe` writes only local state next to the executable:
- `config.json` — active user settings (auto-created on first run)
- `closed_apps_session.json` — queue of apps closed in Battery mode awaiting AC relaunch
- `katana_power.log` — local session/cleanup/relaunch log

---

## Project Structure

```text
KatanaPowerToggle/
├── .github/                  # Issue & PR templates
├── assets/                   # Embedded logo PNG & multi-resolution app ICO
├── scripts/make-icon.ps1     # Generator for assets/logo.png & assets/app.ico
├── tests/SelfTest.cs         # Automated unit & portability verification suite
├── AutoSwitchPolicy.cs       # Debounced AC/Battery state transition coordinator
├── Config.cs                 # JSON config loader, pretty-printer & safety defaults
├── DisplayManager.cs         # Win32 EnumDisplaySettings / ChangeDisplaySettingsEx
├── GpuManager.cs             # Non-waking cfgmgr32 power-state reader & pnputil wrapper
├── MainForm.cs               # WinForms dashboard UI, system tray & live telemetry timer
├── PowerTelemetry.cs         # WMI battery, voltage, watt draw & GPU snapshot reader
├── ProcessManager.cs         # Protected process tree planner, UWP AUMID & unelevated relaunch
├── Program.cs                # STA entry point & single-instance mutex
├── SessionStore.cs           # Closed-app session JSON store & action logger
├── app.manifest              # UAC requireAdministrator manifest
├── build.ps1                 # Zero-dependency .NET 4.x compiler script (/warnaserror+)
└── config.example.json       # Sample configuration template
```

---

## Contributing & Security

- Contributions are welcome! See [CONTRIBUTING.md](CONTRIBUTING.md) for local build/test steps and C# compiler constraints.
- See [SECURITY.md](SECURITY.md) for UAC privilege scope, token handling, and vulnerability reporting.

## License

Licensed under the [MIT License](LICENSE).
