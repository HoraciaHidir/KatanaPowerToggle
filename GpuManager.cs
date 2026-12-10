using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Management;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.ServiceProcess;
using System.Text;

namespace KatanaPowerToggle
{
    public enum GpuStateKind
    {
        Unknown,
        Disabled,
        SleepD3,
        AwakeD0,
        NotFound
    }

    public class GpuStatusInfo
    {
        public GpuStateKind Kind { get; set; }
        public string DisplayText { get; set; }
        public uint ProblemCode { get; set; }
        public int PowerStateCode { get; set; }
    }

    public static class GpuManager
    {
        private const uint CR_SUCCESS = 0x00000000;
        private const uint CM_LOCATE_DEVNODE_NORMAL = 0x00000000;
        private const uint CM_LOCATE_DEVNODE_PHANTOM = 0x00000001;
        private const uint DN_HAS_PROBLEM = 0x00000400;
        private const uint CM_PROB_DISABLED = 22;

        [StructLayout(LayoutKind.Sequential)]
        private struct DEVPROPKEY
        {
            public Guid fmtid;
            public uint pid;
        }

        private static readonly DEVPROPKEY DEVPKEY_Device_PowerData = new DEVPROPKEY
        {
            fmtid = new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"),
            pid = 32
        };

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
        private static extern uint CM_Locate_DevNodeW(out uint pdnDevInst, string pDeviceID, uint ulFlags);

        [DllImport("cfgmgr32.dll")]
        private static extern uint CM_Get_DevNode_Status(out uint pulStatus, out uint pulProblemNumber, uint dnDevInst, uint ulFlags);

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
        private static extern uint CM_Get_DevNode_PropertyW(
            uint dnDevInst,
            ref DEVPROPKEY PropertyKey,
            out uint PropertyType,
            byte[] PropertyBuffer,
            ref uint PropertyBufferSize,
            uint ulFlags);

        public static bool IsAdministrator()
        {
            try
            {
                WindowsIdentity identity = WindowsIdentity.GetCurrent();
                WindowsPrincipal principal = new WindowsPrincipal(identity);
                return principal.IsInRole(WindowsBuiltInRole.Administrator);
            }
            catch
            {
                return false;
            }
        }

        private static string _cachedAutoGpuId = null;
        private static string _cachedAutoGpuName = null;

        public static string ResolveGpuInstanceId(string configuredInstanceId)
        {
            if (!string.IsNullOrEmpty(configuredInstanceId))
            {
                return configuredInstanceId;
            }
            if (!string.IsNullOrEmpty(_cachedAutoGpuId))
            {
                return _cachedAutoGpuId;
            }
            try
            {
                using (ManagementObjectSearcher searcher = new ManagementObjectSearcher(
                    "root\\CIMV2",
                    "SELECT DeviceID, Name FROM Win32_PnPEntity WHERE PNPClass = 'Display' AND DeviceID LIKE 'PCI\\\\VEN_10DE%'"))
                {
                    foreach (ManagementObject obj in searcher.Get())
                    {
                        object val = obj["DeviceID"];
                        if (val != null)
                        {
                            string id = val.ToString();
                            if (!string.IsNullOrEmpty(id))
                            {
                                _cachedAutoGpuId = id;
                                object nameObj = obj["Name"];
                                _cachedAutoGpuName = nameObj != null ? nameObj.ToString() : "";
                                return id;
                            }
                        }
                    }
                }
            }
            catch
            {
            }
            return "";
        }

        public static string GetGpuShortName(string configuredInstanceId)
        {
            string resolvedId = ResolveGpuInstanceId(configuredInstanceId);
            string rawName = _cachedAutoGpuName;

            if (!string.IsNullOrEmpty(resolvedId) &&
                (!string.Equals(resolvedId, _cachedAutoGpuId, StringComparison.OrdinalIgnoreCase) || string.IsNullOrEmpty(rawName)))
            {
                try
                {
                    string escapedId = resolvedId.Replace("\\", "\\\\").Replace("'", "\\'");
                    using (ManagementObjectSearcher searcher = new ManagementObjectSearcher(
                        "root\\CIMV2",
                        "SELECT Name FROM Win32_PnPEntity WHERE DeviceID = '" + escapedId + "'"))
                    {
                        foreach (ManagementObject obj in searcher.Get())
                        {
                            object nameObj = obj["Name"];
                            if (nameObj != null)
                            {
                                rawName = nameObj.ToString();
                                break;
                            }
                        }
                    }
                }
                catch
                {
                }
            }

            if (string.IsNullOrEmpty(rawName))
            {
                return "NVIDIA dGPU";
            }

            string clean = rawName.Trim();
            string[] prefixes = new string[] { "NVIDIA ", "GeForce " };
            for (int i = 0; i < prefixes.Length; i++)
            {
                if (clean.StartsWith(prefixes[i], StringComparison.OrdinalIgnoreCase))
                {
                    clean = clean.Substring(prefixes[i].Length).Trim();
                }
            }
            string[] suffixes = new string[] { " Laptop GPU", " Mobile", " Max-Q" };
            for (int i = 0; i < suffixes.Length; i++)
            {
                if (clean.EndsWith(suffixes[i], StringComparison.OrdinalIgnoreCase))
                {
                    clean = clean.Substring(0, clean.Length - suffixes[i].Length).Trim();
                }
            }

            if (string.IsNullOrEmpty(clean) || clean.Length > 20)
            {
                return "NVIDIA dGPU";
            }
            return clean;
        }

        public static GpuStatusInfo GetGpuStatus(string instanceId)
        {
            GpuStatusInfo info = new GpuStatusInfo();
            info.Kind = GpuStateKind.Unknown;
            info.DisplayText = "Bilinmiyor";

            string resolvedId = ResolveGpuInstanceId(instanceId);
            if (string.IsNullOrEmpty(resolvedId))
            {
                info.Kind = GpuStateKind.NotFound;
                info.DisplayText = "ID Yok";
                return info;
            }

            uint devInst = 0;
            uint cr = CM_Locate_DevNodeW(out devInst, resolvedId, CM_LOCATE_DEVNODE_NORMAL);
            if (cr != CR_SUCCESS)
            {
                cr = CM_Locate_DevNodeW(out devInst, resolvedId, CM_LOCATE_DEVNODE_PHANTOM);
                if (cr != CR_SUCCESS)
                {
                    info.Kind = GpuStateKind.NotFound;
                    info.DisplayText = "Bulunamadı";
                    return info;
                }
            }

            uint status = 0;
            uint problem = 0;
            if (CM_Get_DevNode_Status(out status, out problem, devInst, 0) == CR_SUCCESS)
            {
                info.ProblemCode = problem;
                if ((status & DN_HAS_PROBLEM) != 0 && problem == CM_PROB_DISABLED)
                {
                    info.Kind = GpuStateKind.Disabled;
                    info.DisplayText = "Devre Dışı";
                    return info;
                }
            }

            DEVPROPKEY key = DEVPKEY_Device_PowerData;
            uint propType = 0;
            uint bufSize = 128;
            byte[] buffer = new byte[128];
            cr = CM_Get_DevNode_PropertyW(devInst, ref key, out propType, buffer, ref bufSize, 0);
            if (cr == CR_SUCCESS && bufSize >= 8)
            {
                int powerState = BitConverter.ToInt32(buffer, 4);
                info.PowerStateCode = powerState;
                if (powerState == 4)
                {
                    info.Kind = GpuStateKind.SleepD3;
                    info.DisplayText = "D3 (Uyku)";
                    return info;
                }
                if (powerState == 1)
                {
                    info.Kind = GpuStateKind.AwakeD0;
                    info.DisplayText = "D0 (Aktif)";
                    return info;
                }
                if (powerState >= 1 && powerState <= 4)
                {
                    info.DisplayText = string.Format("Açık (D{0})", powerState - 1);
                    return info;
                }
            }

            info.DisplayText = "Etkin";
            return info;
        }

        public static bool SetGpuEnabled(string instanceId, bool enable, out string message)
        {
            string resolvedId = ResolveGpuInstanceId(instanceId);
            if (string.IsNullOrEmpty(resolvedId))
            {
                message = "NVIDIA GPU aygıtı bulunamadı.";
                return false;
            }

            string verb = enable ? "/enable-device" : "/disable-device";
            string args = string.Format("{0} \"{1}\"", verb, resolvedId);

            try
            {
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = @"C:\Windows\System32\pnputil.exe";
                psi.Arguments = args;
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;

                string gpuLabel = GetGpuShortName(resolvedId);

                using (Process p = Process.Start(psi))
                {
                    StringBuilder stderrBuilder = new StringBuilder();
                    p.ErrorDataReceived += delegate(object sender, DataReceivedEventArgs e)
                    {
                        if (e.Data != null)
                        {
                            if (stderrBuilder.Length > 0) stderrBuilder.Append(' ');
                            stderrBuilder.Append(e.Data);
                        }
                    };
                    p.BeginErrorReadLine();
                    string stdout = p.StandardOutput.ReadToEnd();
                    p.WaitForExit(20000);
                    string stderr = stderrBuilder.ToString();

                    GpuStatusInfo statusAfter = GetGpuStatus(resolvedId);
                    if (enable && statusAfter.Kind != GpuStateKind.Disabled && statusAfter.Kind != GpuStateKind.NotFound)
                    {
                        message = gpuLabel + " etkinleştirildi";
                        return true;
                    }
                    if (!enable && statusAfter.Kind == GpuStateKind.Disabled)
                    {
                        message = gpuLabel + " devre dışı bırakıldı";
                        return true;
                    }
                    if (p.ExitCode == 0)
                    {
                        message = enable ? (gpuLabel + " etkinleştirildi") : (gpuLabel + " devre dışı");
                        return true;
                    }

                    string detail = !string.IsNullOrEmpty(stderr) ? stderr.Trim() : stdout.Trim();
                    if (detail.Length > 120) detail = detail.Substring(0, 120);
                    message = string.Format("pnputil hatası ({0}): {1}", p.ExitCode, detail);
                    return false;
                }
            }
            catch (Exception ex)
            {
                message = "GPU işlem hatası: " + ex.Message;
                return false;
            }
        }

        public static int SetServicesRunning(List<string> serviceNames, bool start)
        {
            if (serviceNames == null || serviceNames.Count == 0)
            {
                return 0;
            }

            int changed = 0;
            for (int i = 0; i < serviceNames.Count; i++)
            {
                string svcName = serviceNames[i];
                if (string.IsNullOrEmpty(svcName)) continue;

                try
                {
                    using (ServiceController sc = new ServiceController(svcName))
                    {
                        ServiceControllerStatus status = sc.Status;
                        if (!start && status != ServiceControllerStatus.Stopped && status != ServiceControllerStatus.StopPending)
                        {
                            if (sc.CanStop)
                            {
                                sc.Stop();
                                sc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(8));
                                changed++;
                            }
                        }
                        else if (start && status != ServiceControllerStatus.Running && status != ServiceControllerStatus.StartPending)
                        {
                            sc.Start();
                            sc.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(8));
                            changed++;
                        }
                    }
                }
                catch
                {
                }
            }
            return changed;
        }
    }
}
