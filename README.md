<p align="center">
  <img src="assets/logo.png" width="96" alt="Katana Power Toggle Logo" />
</p>

<h1 align="center">Katana Power Toggle</h1>

<p align="center">
  Lightweight Windows utility for NVIDIA Optimus gaming laptops (built for MSI Katana GF66) to switch cleanly between Battery and AC power modes without touching screen brightness.
</p>

---

## Features

- **Two-Button Mode Switcher:**
  - **ŞARJ ALETİ YOK (Battery Mode):** Switches display refresh rate to **60 Hz**, disables the NVIDIA dGPU via Device Manager (`pnputil`), pauses auto-respawning helper services (`NvContainerLocalSystem`, `MSI_Companion_Service`), and closes heavy background apps.
  - **ŞARJ ALETİ VAR (AC Mode):** Restores display refresh rate to **144 Hz**, re-enables the NVIDIA dGPU, restarts paused services, and relaunches configured user apps **unelevated** (standard desktop token).
- **Optional Auto Mode (`Otomatik Mod`):**
  - Toggleable switch at the top of the window and in the System Tray menu (`NotifyIcon`).
  - Monitors AC plug/unplug events (`SystemEvents.PowerModeChanged` + WMI polling) with a **2-second debounce** so brief cable flickers are ignored.
  - Persists preference in `config.json`.
- **Brightness Untouched:** Never modifies screen brightness (`WmiMonitorBrightness`).
- **Process Tree Protection:** Protects configured critical processes and the full descendant process tree of protected ancestors (e.g., IDE/agent processes and their child servers).
- **Non-Waking GPU & Live Telemetry:** Reads live battery %, Watt draw, refresh rate, and dGPU status (`D0` / `D3` / `Disabled`) via `cfgmgr32.dll` and WMI without waking the NVIDIA GPU via `nvidia-smi`.
- **Zero External Dependencies:** Pure GDI+ `.NET Framework 4.x` WinForms (~215 KB standalone `.exe`, ~10–15 MB RAM, zero GPU acceleration overhead).

## Requirements

- Windows 10 / 11 (x64)
- Built-in `.NET Framework 4.x` (`C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe`)
- Administrator privileges via standard UAC prompt (`app.manifest` -> `requireAdministrator`) for `pnputil` and Windows service control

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

## Configuration (`config.json`)

On first launch, `KatanaPowerToggle.exe` creates `config.json` next to the executable (ignored by git). You can also copy `config.example.json` to `config.json` and customize:

- `BatteryRefreshRate` / `AcRefreshRate`: Target refresh rates (`60` / `144`).
- `AutoSwitchEnabled` / `AutoSwitchDebounceSeconds`: Auto Mode toggle and debounce delay.
- `GpuInstanceId`: Leave `""` to auto-detect the first NVIDIA `PCI\VEN_10DE*` display adapter, or specify an explicit PnP Instance ID.
- `KillProcesses` & `KillPythonScriptsMatching`: Background apps and Python scripts to stop on battery.
- `ProtectedProcesses` & `ProtectedAncestors`: Processes (and all child processes) that will never be terminated.
- `AppsToRelaunchOnAc`: Applications to relaunch unelevated when switching back to AC mode.

## License

[MIT](LICENSE)
