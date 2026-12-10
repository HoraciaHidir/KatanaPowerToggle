# Security Policy

## Privilege Scope & Architecture

`KatanaPowerToggle` runs strictly locally on Windows with zero network connections or telemetry:

- **Elevation (`requireAdministrator`):** Required by `app.manifest` solely to invoke `C:\Windows\System32\pnputil.exe` (`/enable-device`, `/disable-device`) and start/stop configured Windows services (`ServiceController`).
- **Unelevated App Relaunch (`ProcessManager.RelaunchFromSessionAndConfig` / `StartUnelevated`):** When returning to AC mode, user applications from `closed_apps_session.json` and `AppsToRelaunchOnAc` are relaunched without administrator privileges using a multi-step unelevated chain:
  1. **Primary (`StartViaExplorerCom`):** Invokes the interactive desktop shell's `IShellDispatch2.ShellExecute` via Explorer COM (`explorer.exe`).
  2. **Secondary (`explorer.exe` / `StartViaShellToken`):** Falls back to `explorer.exe "<path>"` (for UWP `shell:AppsFolder\<AUMID>` or argument-free executables) and desktop shell primary token duplication (`CreateProcessWithTokenW`).
  3. **Last-resort fallback:** Only if all three unelevated paths fail for a standard non-UWP desktop executable does `Process.Start` run directly.
- **Configuration & Runtime Safety:** `config.json`, `closed_apps_session.json`, and `katana_power.log` stay strictly local and are gitignored; `ConfigManager.EnsureSafetyDefaults` enforces protection for critical system/IDE processes.

## Reporting a Vulnerability

If you discover a security issue (such as privilege escalation during relaunch, unsafe process matching, or unintended device/service manipulation):

1. Please **do not** disclose exploit details in a public GitHub Issue.
2. Report privately via GitHub Security Advisories (**Security > Report a vulnerability** on this repository) or reach out via [mrhidir.com.tr](https://mrhidir.com.tr).
