# Contributing to Katana Power Toggle

Thank you for helping improve **Katana Power Toggle**!

## Code & Build Constraints

1. **Zero external dependencies / `.NET Framework 4.x` (`csc.exe`):** All C# files compile directly via `C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe` with `/warnaserror+` (`build.ps1`). Keep C# syntax compatible with C# 5 and ensure zero compiler warnings.
2. **Never commit binaries or local config:** Do not commit `.exe`, `.pdb`, or your personal `config.json`.
3. **Preserve brightness & safety invariants:** Never modify `WmiMonitorBrightness`, and keep `ProtectedProcesses` / `ProtectedAncestors` safeguards intact in `ConfigManager.EnsureSafetyDefaults`.
4. **Avoid hardcoded hardware assumptions:** Use `GpuManager.GetGpuShortName(...)`, `GpuManager.ResolveGpuInstanceId(...)`, and `_config.BatteryRefreshRate` / `_config.AcRefreshRate` rather than hardcoding specific laptop/GPU models or Hz values.

## Build & Verification

```powershell
# Build both KatanaPowerToggle.exe and tests\SelfTest.exe
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1

# Run automated verification suite (must print ALL TESTS PASSED)
.\tests\SelfTest.exe
```

## Pull Request Process

1. Fork the repository and create a branch from `main`.
2. Add or update unit tests in `tests/SelfTest.cs` covering your changes.
3. Update `README.md` and `README.tr.md` if configuration keys or user-facing behavior changed.
