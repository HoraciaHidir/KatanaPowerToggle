using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Management;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;

namespace KatanaPowerToggle
{
    internal static class SelfTest
    {
        [DllImport("kernel32.dll")]
        private static extern uint GetCurrentThreadId();

        [DllImport("user32.dll")]
        private static extern IntPtr GetThreadDesktop(uint dwThreadId);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern bool GetUserObjectInformation(
            IntPtr hObj, int nIndex, StringBuilder pvInfo, int nLength, out int lpnLengthNeeded);

        private static string GetCurrentDesktopName()
        {
            StringBuilder sb = new StringBuilder(256);
            int needed;
            if (GetUserObjectInformation(GetThreadDesktop(GetCurrentThreadId()), 2, sb, sb.Capacity, out needed))
            {
                return sb.ToString();
            }
            return "";
        }

        private static int Main()
        {
            try
            {
                TestConfigRoundTrip();
                TestAutoSwitchPolicy();
                TestSessionStoreAndRecordExtraction();
                TestProtectedProcessTree();
                TestDisplayRefreshAndBrightnessInvariant();
                TestGpuStatusNonWaking();
                TestTelemetry();
                TestLogoAndIconAssets();
                Console.WriteLine("ALL TESTS PASSED");
                return 0;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("TEST FAILED: " + ex.ToString());
                return 1;
            }
        }

        private static void Assert(bool condition, string message)
        {
            if (!condition)
            {
                throw new Exception("Assertion failed: " + message);
            }
        }

        private static int ReadBrightness()
        {
            using (ManagementObjectSearcher s = new ManagementObjectSearcher(
                "root\\WMI", "SELECT CurrentBrightness FROM WmiMonitorBrightness"))
            {
                foreach (ManagementObject obj in s.Get())
                {
                    return Convert.ToInt32(obj["CurrentBrightness"]);
                }
            }
            return -1;
        }

        private static void TestConfigRoundTrip()
        {
            string appDir = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, ".."));
            string realConfigPath = ConfigManager.GetConfigPath(appDir);
            AppConfig realCfg = ConfigManager.LoadOrCreate(realConfigPath);
            Assert(File.Exists(realConfigPath), "config.json should exist in app dir");
            Assert(realCfg.BatteryRefreshRate == 60, "BatteryRefreshRate should be 60");
            Assert(realCfg.AcRefreshRate == 144, "AcRefreshRate should be 144");
            Assert(realCfg.AutoSwitchDebounceSeconds >= 1, "AutoSwitchDebounceSeconds should be >= 1");
            Assert(realCfg.AppsToRelaunchOnAc.Count >= 1, "AppsToRelaunchOnAc should have >= 1 entry");

            AppConfig defCfg = AppConfig.CreateDefault();
            Assert(defCfg.GpuInstanceId == "", "Default GpuInstanceId should be blank for auto-detection");

            string tempPath = Path.Combine(Path.GetTempPath(), "katana_test_config_" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                AppConfig custom = AppConfig.CreateDefault();
                custom.AutoSwitchEnabled = true;
                custom.AutoSwitchDebounceSeconds = 3;
                custom.BatteryRefreshRate = 0;
                custom.AcRefreshRate = 0;
                custom.AppsToRelaunchOnAc[0].Arguments = @"--dir C:\Test\";
                custom.ProtectedProcesses.Clear();
                ConfigManager.Save(tempPath, custom);

                AppConfig reloaded = ConfigManager.LoadOrCreate(tempPath);
                Assert(reloaded.AutoSwitchEnabled == true, "AutoSwitchEnabled should round-trip as true");
                Assert(reloaded.AutoSwitchDebounceSeconds == 3, "AutoSwitchDebounceSeconds should round-trip as 3");
                Assert(reloaded.BatteryRefreshRate == 60, "Zero BatteryRefreshRate should default to 60");
                Assert(reloaded.AcRefreshRate == 144, "Zero AcRefreshRate should default to 144");
                Assert(reloaded.AppsToRelaunchOnAc[0].Arguments == @"--dir C:\Test\", "Trailing backslash in Arguments must round-trip cleanly");
                Assert(reloaded.ProtectedProcesses.Contains("Antigravity"), "Antigravity must always be re-injected as protected");
                Assert(reloaded.ProtectedProcesses.Contains("language_server"), "language_server must always be re-injected as protected");
                Assert(reloaded.ProtectedProcesses.Contains("Cloudflare WARP"), "Cloudflare WARP must always be re-injected as protected");
            }
            finally
            {
                if (File.Exists(tempPath)) File.Delete(tempPath);
            }
            Console.WriteLine("[PASS] TestConfigRoundTrip");
        }

        private static void TestAutoSwitchPolicy()
        {
            bool targetOnline;

            // 1. Disabled mode ignores transitions
            AutoSwitchCoordinator coord = new AutoSwitchCoordinator(true, false);
            Assert(!coord.OnPowerLineObserved(false, out targetOnline), "Disabled coordinator should not schedule transition");
            Assert(!coord.HasPendingTransition, "Disabled coordinator should have no pending transition");

            // 2. Enabling does not trigger immediately on current state
            coord.SetEnabled(true, false);
            Assert(!coord.HasPendingTransition, "SetEnabled should not fire immediately");
            Assert(!coord.OnPowerLineObserved(false, out targetOnline), "Same state should not trigger");

            // 3. Battery -> AC transition schedules SwitchToAc
            Assert(coord.OnPowerLineObserved(true, out targetOnline), "Battery->AC should schedule");
            Assert(targetOnline == true, "targetOnline should be true");
            Assert(coord.ResolveAfterDebounce(true) == AutoAction.SwitchToAc, "Should resolve to SwitchToAc");

            // 4. AC -> Battery transition schedules SwitchToBattery
            Assert(coord.OnPowerLineObserved(false, out targetOnline), "AC->Battery should schedule");
            Assert(targetOnline == false, "targetOnline should be false");
            Assert(coord.ResolveAfterDebounce(false) == AutoAction.SwitchToBattery, "Should resolve to SwitchToBattery");

            // 5. Flicker / wobble returns to previous state before debounce expires -> cancels
            Assert(coord.OnPowerLineObserved(true, out targetOnline), "Should schedule Battery->AC");
            Assert(coord.ResolveAfterDebounce(false) == AutoAction.None, "Flicker back to Battery should cancel transition");

            // 6. Manual override cancels pending transition
            Assert(coord.OnPowerLineObserved(true, out targetOnline), "Should schedule");
            coord.OnManualOverride(true);
            Assert(!coord.HasPendingTransition, "Manual override should cancel pending transition");
            Assert(coord.ResolveAfterDebounce(true) == AutoAction.None, "After manual override resolve should be None");

            Console.WriteLine("[PASS] TestAutoSwitchPolicy");
        }

        private static void TestSessionStoreAndRecordExtraction()
        {
            AppConfig cfg = AppConfig.CreateDefault();
            cfg.KillPythonScriptsMatching.Add("sample_worker.py");

            // 1. Verify PrettyPrintJson handles strings ending in escaped backslashes cleanly
            string trickyRaw = "{\"Path\":\"C:\\\\foo\\\\\",\"Note\":\"\\\"quoted\\\"\"}";
            string pretty = ConfigManager.PrettyPrintJson(trickyRaw);
            Assert(pretty.Contains("\n"), "PrettyPrintJson should format JSON with newlines");

            // 2. Verify ExtractClosedAppRecords deduplicates multi-process apps & skips helpers
            List<ProcInfo> fakeTargets = new List<ProcInfo>();
            fakeTargets.Add(new ProcInfo { Pid = 101, ParentPid = 1, BaseName = "chrome", ExecutablePath = @"C:\Windows\System32\notepad.exe", CommandLine = "\"notepad.exe\" --profile-directory=Default" });
            fakeTargets.Add(new ProcInfo { Pid = 102, ParentPid = 101, BaseName = "chrome", ExecutablePath = @"C:\Windows\System32\notepad.exe", CommandLine = "\"notepad.exe\" --type=renderer" });
            fakeTargets.Add(new ProcInfo { Pid = 201, ParentPid = 1, BaseName = "Lively.Watchdog", ExecutablePath = @"C:\Windows\System32\notepad.exe", CommandLine = "" });
            fakeTargets.Add(new ProcInfo { Pid = 202, ParentPid = 1, BaseName = "Lively", ExecutablePath = @"C:\Windows\System32\notepad.exe", CommandLine = "" });
            fakeTargets.Add(new ProcInfo { Pid = 203, ParentPid = 202, BaseName = "mpv", ExecutablePath = @"C:\Windows\System32\notepad.exe", CommandLine = "" });
            fakeTargets.Add(new ProcInfo { Pid = 301, ParentPid = 1, BaseName = "ollama app", ExecutablePath = @"C:\Windows\System32\notepad.exe", CommandLine = "" });
            fakeTargets.Add(new ProcInfo { Pid = 302, ParentPid = 301, BaseName = "ollama", ExecutablePath = @"C:\Windows\System32\notepad.exe", CommandLine = "ollama.exe serve" });
            fakeTargets.Add(new ProcInfo { Pid = 401, ParentPid = 1, BaseName = "steam", ExecutablePath = @"C:\Windows\System32\notepad.exe", CommandLine = "\"steam.exe\" -silent" });
            fakeTargets.Add(new ProcInfo { Pid = 402, ParentPid = 401, BaseName = "steamwebhelper", ExecutablePath = @"C:\Windows\System32\notepad.exe", CommandLine = "" });
            fakeTargets.Add(new ProcInfo { Pid = 501, ParentPid = 1, BaseName = "NVIDIA Overlay", ExecutablePath = @"C:\Windows\System32\notepad.exe", CommandLine = "" });
            fakeTargets.Add(new ProcInfo { Pid = 601, ParentPid = 1, BaseName = "pythonw", ExecutablePath = @"C:\Windows\System32\notepad.exe", CommandLine = "\"C:\\py\\pythonw.exe\" \"D:\\scripts\\sample_worker.py\"" });
            fakeTargets.Add(new ProcInfo { Pid = 602, ParentPid = 601, BaseName = "pythonw", ExecutablePath = @"C:\Windows\System32\notepad.exe", CommandLine = "\"C:\\uv\\pythonw.exe\" \"D:\\scripts\\sample_worker.py\"" });

            List<ClosedAppRecord> extracted = ProcessManager.ExtractClosedAppRecords(cfg, fakeTargets);
            Assert(extracted.Count == 5, "Expected 5 deduplicated records (chrome, Lively, ollama app, steam, sample_worker.py), got " + extracted.Count);

            bool hasSteamSilent = false;
            bool hasCleanChrome = false;
            bool hasPythonParentOnly = false;
            for (int i = 0; i < extracted.Count; i++)
            {
                ClosedAppRecord r = extracted[i];
                Assert(!string.Equals(r.DisplayName, "NVIDIA Overlay", StringComparison.OrdinalIgnoreCase), "Skipped helper must not be recorded");
                Assert(!string.Equals(r.DisplayName, "mpv", StringComparison.OrdinalIgnoreCase), "mpv must not be recorded");
                Assert(!string.Equals(r.DisplayName, "ollama", StringComparison.OrdinalIgnoreCase), "ollama daemon must be skipped when ollama app is present");
                if (string.Equals(r.DisplayName, "steam", StringComparison.OrdinalIgnoreCase) && r.Arguments == "-silent") hasSteamSilent = true;
                if (string.Equals(r.DisplayName, "chrome", StringComparison.OrdinalIgnoreCase) && r.Arguments == "") hasCleanChrome = true;
                if (string.Equals(r.DisplayName, "sample_worker.py", StringComparison.OrdinalIgnoreCase) && r.Arguments.Contains("sample_worker.py")) hasPythonParentOnly = true;
            }
            Assert(hasSteamSilent, "Steam should retain -silent argument");
            Assert(hasCleanChrome, "Chrome should relaunch cleanly without volatile flags");
            Assert(hasPythonParentOnly, "Python script record should capture script args cleanly");

            // 3. Verify TryGetUwpAumid on live SearchHost if present
            List<ProcInfo> live = ProcessManager.GetProcessSnapshot();
            for (int i = 0; i < live.Count; i++)
            {
                if (string.Equals(live[i].BaseName, "SearchHost", StringComparison.OrdinalIgnoreCase))
                {
                    string aumid = ProcessManager.TryGetUwpAumid(live[i].Pid);
                    Assert(!string.IsNullOrEmpty(aumid), "TryGetUwpAumid should resolve SearchHost AUMID");
                    break;
                }
            }

            // 4. Verify SessionStore MergeAndSave / LoadSession / GetPendingCount / ClearSession
            string tempSession = Path.Combine(Path.GetTempPath(), "katana_session_" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                int count1 = SessionStore.MergeAndSave(tempSession, extracted);
                Assert(count1 == 5, "MergeAndSave should store 5 records");
                int count2 = SessionStore.MergeAndSave(tempSession, extracted);
                Assert(count2 == 5, "Duplicate MergeAndSave should stay at 5 records");
                Assert(SessionStore.GetPendingCount(tempSession) == 5, "GetPendingCount should return 5");

                ClosedAppSession loaded = SessionStore.LoadSession(tempSession);
                Assert(loaded.Apps.Count == 5, "Reloaded session should have 5 records");
                Assert(loaded.Apps[0].Executable == @"C:\Windows\System32\notepad.exe", "Executable path must survive round-trip");

                SessionStore.ClearSession(tempSession);
                Assert(SessionStore.GetPendingCount(tempSession) == 0, "ClearSession should reset pending count to 0");
            }
            finally
            {
                if (File.Exists(tempSession)) File.Delete(tempSession);
            }

            Console.WriteLine("[PASS] TestSessionStoreAndRecordExtraction");
        }

        private static void TestProtectedProcessTree()
        {
            // 1. Deterministic synthetic tree test (portable across any Windows machine)
            AppConfig synthCfg = AppConfig.CreateDefault();
            List<ProcInfo> synthProcs = new List<ProcInfo>
            {
                new ProcInfo { Pid = 1000, ParentPid = 1, Name = "Antigravity.exe", BaseName = "Antigravity", CommandLine = "" },
                new ProcInfo { Pid = 1001, ParentPid = 1000, Name = "node.exe", BaseName = "node", CommandLine = "" },
                new ProcInfo { Pid = 1002, ParentPid = 1001, Name = "python.exe", BaseName = "python", CommandLine = "" },
                new ProcInfo { Pid = 2000, ParentPid = 1, Name = "Spotify.exe", BaseName = "Spotify", CommandLine = "" }
            };
            HashSet<int> synthProtected = ProcessManager.BuildProtectedPidSet(synthCfg, synthProcs);
            Assert(synthProtected.Contains(1000), "Protected ancestor PID must be protected");
            Assert(synthProtected.Contains(1001), "Direct child of protected ancestor must be protected");
            Assert(synthProtected.Contains(1002), "Grandchild of protected ancestor must be protected");
            Assert(!synthProtected.Contains(2000), "Unrelated background app should not be marked protected");

            // 2. Live process snapshot verification
            string appDir = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, ".."));
            AppConfig cfg = ConfigManager.LoadOrCreate(ConfigManager.GetConfigPath(appDir));

            List<ProcInfo> allProcs = ProcessManager.GetProcessSnapshot();
            Assert(allProcs.Count > 10, "Should enumerate running processes via WMI");

            CleanupPlan plan = ProcessManager.PlanBatteryCleanup(cfg);

            for (int i = 0; i < allProcs.Count; i++)
            {
                ProcInfo p = allProcs[i];
                if (string.Equals(p.BaseName, "Antigravity", StringComparison.OrdinalIgnoreCase))
                {
                    Assert(plan.ProtectedPids.Contains(p.Pid), "Antigravity PID must be protected: " + p.Pid);
                }
                if (string.Equals(p.BaseName, "language_server", StringComparison.OrdinalIgnoreCase))
                {
                    Assert(plan.ProtectedPids.Contains(p.Pid), "language_server PID must be protected: " + p.Pid);
                }
                if (string.Equals(p.BaseName, "Cloudflare WARP", StringComparison.OrdinalIgnoreCase))
                {
                    Assert(plan.ProtectedPids.Contains(p.Pid), "Cloudflare WARP PID must be protected: " + p.Pid);
                }
            }

            for (int i = 0; i < plan.TargetsToKill.Count; i++)
            {
                ProcInfo target = plan.TargetsToKill[i];
                Assert(!plan.ProtectedPids.Contains(target.Pid), "Target must never overlap with protected PIDs: " + target.Name);
            }

            Console.WriteLine(string.Format(
                "[PASS] TestProtectedProcessTree (protected={0}, plannedTargets={1})",
                plan.ProtectedPids.Count, plan.TargetsToKill.Count));
        }

        private static void TestDisplayRefreshAndBrightnessInvariant()
        {
            AppConfig cfg = AppConfig.CreateDefault();
            DisplayModeInfo initial = DisplayManager.GetCurrentMode();
            Assert(initial != null, "Should read current display mode");
            List<int> rates = DisplayManager.GetSupportedRefreshRatesForCurrentResolution();
            Assert(rates.Count >= 1, "Display should report at least one supported refresh rate");

            int initialBrightness = ReadBrightness();
            Assert(initialBrightness >= 0, "Should read WmiMonitorBrightness");

            bool supportsConfiguredRates = rates.Contains(cfg.BatteryRefreshRate) && rates.Contains(cfg.AcRefreshRate);
            string desktopName = GetCurrentDesktopName();
            if (!supportsConfiguredRates || !string.Equals(desktopName, "Default", StringComparison.OrdinalIgnoreCase))
            {
                Console.WriteLine(string.Format(
                    "[PASS] TestDisplayRefreshAndBrightnessInvariant (enumerated=[{0}], current={1}Hz, brightness={2}; live switch skipped on desktop '{3}')",
                    string.Join(",", rates.ToArray()), initial.Frequency, initialBrightness, desktopName));
                return;
            }

            try
            {
                string msgAc;
                bool okAc = DisplayManager.SetRefreshRate(cfg.AcRefreshRate, out msgAc);
                Assert(okAc, "Switching to AC Hz failed: " + msgAc);
                Assert(DisplayManager.GetCurrentMode().Frequency == cfg.AcRefreshRate, "Current Hz should match AcRefreshRate");
                Assert(ReadBrightness() == initialBrightness, "Brightness must remain unchanged after switching to AcRefreshRate");

                string msgBat;
                bool okBat = DisplayManager.SetRefreshRate(cfg.BatteryRefreshRate, out msgBat);
                Assert(okBat, "Switching to Battery Hz failed: " + msgBat);
                Assert(DisplayManager.GetCurrentMode().Frequency == cfg.BatteryRefreshRate, "Current Hz should match BatteryRefreshRate");
                Assert(ReadBrightness() == initialBrightness, "Brightness must remain unchanged after switching to BatteryRefreshRate");
            }
            finally
            {
                string restoreMsg;
                DisplayManager.SetRefreshRate(initial.Frequency, out restoreMsg);
            }

            Assert(DisplayManager.GetCurrentMode().Frequency == initial.Frequency, "Original Hz should be restored");
            Console.WriteLine(string.Format(
                "[PASS] TestDisplayRefreshAndBrightnessInvariant (restored={0}Hz, brightness={1})",
                initial.Frequency, initialBrightness));
        }

        private static void TestGpuStatusNonWaking()
        {
            AppConfig cfg = AppConfig.CreateDefault();
            string gpuId = GpuManager.ResolveGpuInstanceId(cfg.GpuInstanceId);
            Assert(!string.IsNullOrEmpty(gpuId), "Auto-detected NVIDIA GPU instance ID should not be empty");
            string gpuLabel = GpuManager.GetGpuShortName(gpuId);
            Assert(!string.IsNullOrEmpty(gpuLabel), "GPU short label should not be empty");
            GpuStatusInfo gpu = GpuManager.GetGpuStatus(gpuId);
            Assert(gpu != null, "GpuStatusInfo should not be null");
            Assert(gpu.Kind != GpuStateKind.NotFound, "NVIDIA GPU device node should be found: " + gpu.DisplayText);
            Console.WriteLine(string.Format(
                "[PASS] TestGpuStatusNonWaking (Label={0}, Kind={1}, Text={2}, PowerStateCode={3})",
                gpuLabel, gpu.Kind, gpu.DisplayText, gpu.PowerStateCode));
        }

        private static void TestTelemetry()
        {
            AppConfig cfg = AppConfig.CreateDefault();
            TelemetrySnapshot snap = PowerTelemetry.Read(GpuManager.ResolveGpuInstanceId(cfg.GpuInstanceId));
            Assert(snap != null, "TelemetrySnapshot should not be null");
            Assert(snap.FullChargeMWh > 0, "FullChargeMWh should be > 0");
            Assert(snap.VoltageMv > 0 && snap.VoltageVolts > 10.0, "VoltageMv/VoltageVolts should be valid (> 10V)");
            Assert(snap.RefreshRateHz > 0, "RefreshRateHz should be > 0");
            Console.WriteLine(string.Format(
                "[PASS] TestTelemetry (Pct={0}%, V={1:0.00}V, Rem={2}mWh, Full={3}mWh, W={4:0.0}W, Hz={5}, GPU={6})",
                snap.ChargePct, snap.VoltageVolts, snap.RemainingMWh, snap.FullChargeMWh, snap.PowerWatts, snap.RefreshRateHz, snap.GpuStatus.DisplayText));
        }

        private static void TestLogoAndIconAssets()
        {
            string appDir = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, ".."));
            string pngPath = Path.Combine(appDir, "assets\\logo.png");
            string icoPath = Path.Combine(appDir, "assets\\app.ico");
            string exePath = Path.Combine(appDir, "KatanaPowerToggle.exe");

            Assert(File.Exists(pngPath), "assets\\logo.png must exist");
            Assert(File.Exists(icoPath), "assets\\app.ico must exist");
            Assert(File.Exists(exePath), "KatanaPowerToggle.exe must exist");

            using (Image img = Image.FromFile(pngPath))
            {
                Assert(img.Width == 256 && img.Height == 256, "logo.png must be 256x256");
            }
            using (Icon ico = new Icon(icoPath))
            {
                Assert(ico.Width > 0 && ico.Height > 0, "app.ico must load cleanly");
            }
            using (Icon assoc = Icon.ExtractAssociatedIcon(exePath))
            {
                Assert(assoc != null && assoc.Width > 0, "KatanaPowerToggle.exe must have embedded Win32 icon");
            }

            Assembly appAsm = Assembly.LoadFrom(exePath);
            string[] names = appAsm.GetManifestResourceNames();
            bool hasLogoRes = false;
            for (int i = 0; i < names.Length; i++)
            {
                if (string.Equals(names[i], "KatanaPowerToggle.logo.png", StringComparison.Ordinal))
                {
                    hasLogoRes = true;
                    break;
                }
            }
            Assert(hasLogoRes, "KatanaPowerToggle.exe must embed KatanaPowerToggle.logo.png resource");

            Console.WriteLine("[PASS] TestLogoAndIconAssets (256x256 PNG, multi-size ICO, embedded resource + win32icon)");
        }
    }
}
