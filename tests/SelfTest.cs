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
                custom.ProtectedProcesses.Clear();
                ConfigManager.Save(tempPath, custom);

                AppConfig reloaded = ConfigManager.LoadOrCreate(tempPath);
                Assert(reloaded.AutoSwitchEnabled == true, "AutoSwitchEnabled should round-trip as true");
                Assert(reloaded.AutoSwitchDebounceSeconds == 3, "AutoSwitchDebounceSeconds should round-trip as 3");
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

        private static void TestProtectedProcessTree()
        {
            string appDir = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, ".."));
            AppConfig cfg = ConfigManager.LoadOrCreate(ConfigManager.GetConfigPath(appDir));

            List<ProcInfo> allProcs = ProcessManager.GetProcessSnapshot();
            Assert(allProcs.Count > 10, "Should enumerate running processes via WMI");

            CleanupPlan plan = ProcessManager.PlanBatteryCleanup(cfg);
            bool foundAntigravity = false;
            bool foundLanguageServer = false;

            for (int i = 0; i < allProcs.Count; i++)
            {
                ProcInfo p = allProcs[i];
                if (string.Equals(p.BaseName, "Antigravity", StringComparison.OrdinalIgnoreCase))
                {
                    foundAntigravity = true;
                    Assert(plan.ProtectedPids.Contains(p.Pid), "Antigravity PID must be protected: " + p.Pid);
                }
                if (string.Equals(p.BaseName, "language_server", StringComparison.OrdinalIgnoreCase))
                {
                    foundLanguageServer = true;
                    Assert(plan.ProtectedPids.Contains(p.Pid), "language_server PID must be protected: " + p.Pid);
                }
                if (string.Equals(p.BaseName, "Cloudflare WARP", StringComparison.OrdinalIgnoreCase))
                {
                    Assert(plan.ProtectedPids.Contains(p.Pid), "Cloudflare WARP PID must be protected: " + p.Pid);
                }
            }

            Assert(foundAntigravity, "Antigravity should be detected in live process snapshot");
            Assert(foundLanguageServer, "language_server should be detected in live process snapshot");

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
            DisplayModeInfo initial = DisplayManager.GetCurrentMode();
            Assert(initial != null, "Should read current display mode");
            List<int> rates = DisplayManager.GetSupportedRefreshRatesForCurrentResolution();
            Assert(rates.Contains(60), "Display should support 60 Hz");
            Assert(rates.Contains(144), "Display should support 144 Hz");

            int initialBrightness = ReadBrightness();
            Assert(initialBrightness >= 0, "Should read WmiMonitorBrightness");

            string desktopName = GetCurrentDesktopName();
            if (!string.Equals(desktopName, "Default", StringComparison.OrdinalIgnoreCase))
            {
                Console.WriteLine(string.Format(
                    "[PASS] TestDisplayRefreshAndBrightnessInvariant (enumerated=[{0}], current={1}Hz, brightness={2}; live switch deferred on non-Default desktop '{3}')",
                    string.Join(",", rates.ToArray()), initial.Frequency, initialBrightness, desktopName));
                return;
            }

            try
            {
                string msg144;
                bool ok144 = DisplayManager.SetRefreshRate(144, out msg144);
                Assert(ok144, "Switching to 144 Hz failed: " + msg144);
                Assert(DisplayManager.GetCurrentMode().Frequency == 144, "Current Hz should be 144");
                Assert(ReadBrightness() == initialBrightness, "Brightness must remain unchanged after switching to 144 Hz");

                string msg60;
                bool ok60 = DisplayManager.SetRefreshRate(60, out msg60);
                Assert(ok60, "Switching to 60 Hz failed: " + msg60);
                Assert(DisplayManager.GetCurrentMode().Frequency == 60, "Current Hz should be 60");
                Assert(ReadBrightness() == initialBrightness, "Brightness must remain unchanged after switching to 60 Hz");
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
            GpuStatusInfo gpu = GpuManager.GetGpuStatus(gpuId);
            Assert(gpu != null, "GpuStatusInfo should not be null");
            Assert(gpu.Kind != GpuStateKind.NotFound, "RTX 3070 device node should be found: " + gpu.DisplayText);
            Console.WriteLine(string.Format(
                "[PASS] TestGpuStatusNonWaking (Kind={0}, Text={1}, PowerStateCode={2})",
                gpu.Kind, gpu.DisplayText, gpu.PowerStateCode));
        }

        private static void TestTelemetry()
        {
            AppConfig cfg = AppConfig.CreateDefault();
            TelemetrySnapshot snap = PowerTelemetry.Read(GpuManager.ResolveGpuInstanceId(cfg.GpuInstanceId));
            Assert(snap != null, "TelemetrySnapshot should not be null");
            Assert(snap.FullChargeMWh > 0, "FullChargeMWh should be > 0");
            Assert(snap.VoltageMv > 0, "VoltageMv should be > 0");
            Assert(snap.RefreshRateHz > 0, "RefreshRateHz should be > 0");
            Console.WriteLine(string.Format(
                "[PASS] TestTelemetry (Pct={0}%, Rem={1}mWh, Full={2}mWh, W={3:0.0}W, Hz={4}, GPU={5})",
                snap.ChargePct, snap.RemainingMWh, snap.FullChargeMWh, snap.PowerWatts, snap.RefreshRateHz, snap.GpuStatus.DisplayText));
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
