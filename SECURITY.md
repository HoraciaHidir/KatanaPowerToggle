# Security Policy

## Privilege Scope & Architecture

`KatanaPowerToggle` runs strictly locally on Windows with zero network connections or telemetry:

- **Elevation (`requireAdministrator`):** Required by `app.manifest` solely to invoke `C:\Windows\System32\pnputil.exe` (`/enable-device`, `/disable-device`) and start/stop configured Windows services (`ServiceController`).
- **Unelevated App Relaunch:** When returning to AC mode, `ProcessManager.RelaunchAppsUnelevated` duplicates the desktop shell (`explorer.exe`) primary token via `CreateProcessWithTokenW` so user applications (`AppsToRelaunchOnAc`) do **not** inherit administrator privileges.
- **Configuration Safety:** `config.json` is gitignored and `ConfigManager.EnsureSafetyDefaults` enforces protection for critical system/IDE processes.

## Reporting a Vulnerability

If you discover a security issue (such as privilege escalation during relaunch, unsafe process matching, or unintended device/service manipulation):

1. Please **do not** disclose exploit details in a public GitHub Issue.
2. Report privately via GitHub Security Advisories (**Security > Report a vulnerability** on this repository) or reach out via [mrhidir.com.tr](https://mrhidir.com.tr).
