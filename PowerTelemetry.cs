using System;
using System.Management;

namespace KatanaPowerToggle
{
    public class TelemetrySnapshot
    {
        public int ChargePct { get; set; }
        public int RemainingMWh { get; set; }
        public int FullChargeMWh { get; set; }
        public double PowerWatts { get; set; }
        public int VoltageMv { get; set; }
        public bool PowerOnline { get; set; }
        public bool Charging { get; set; }
        public bool Discharging { get; set; }
        public int RefreshRateHz { get; set; }
        public GpuStatusInfo GpuStatus { get; set; }

        public TelemetrySnapshot()
        {
            GpuStatus = new GpuStatusInfo();
            GpuStatus.DisplayText = "Bilinmiyor";
        }
    }

    public static class PowerTelemetry
    {
        public static TelemetrySnapshot Read(string gpuInstanceId)
        {
            TelemetrySnapshot snap = new TelemetrySnapshot();

            DisplayModeInfo mode = DisplayManager.GetCurrentMode();
            if (mode != null)
            {
                snap.RefreshRateHz = mode.Frequency;
            }

            snap.GpuStatus = GpuManager.GetGpuStatus(gpuInstanceId);

            try
            {
                using (ManagementObjectSearcher searcher = new ManagementObjectSearcher(
                    "root\\CIMV2", "SELECT EstimatedChargeRemaining FROM Win32_Battery"))
                {
                    foreach (ManagementObject obj in searcher.Get())
                    {
                        if (obj["EstimatedChargeRemaining"] != null)
                        {
                            snap.ChargePct = Convert.ToInt32(obj["EstimatedChargeRemaining"]);
                        }
                        break;
                    }
                }
            }
            catch
            {
            }

            try
            {
                using (ManagementObjectSearcher searcher = new ManagementObjectSearcher(
                    "root\\WMI", "SELECT FullChargedCapacity FROM BatteryFullChargedCapacity"))
                {
                    foreach (ManagementObject obj in searcher.Get())
                    {
                        if (obj["FullChargedCapacity"] != null)
                        {
                            snap.FullChargeMWh = Convert.ToInt32(obj["FullChargedCapacity"]);
                        }
                        break;
                    }
                }
            }
            catch
            {
            }

            try
            {
                using (ManagementObjectSearcher searcher = new ManagementObjectSearcher(
                    "root\\WMI",
                    "SELECT RemainingCapacity, DischargeRate, ChargeRate, Voltage, PowerOnline, Charging, Discharging FROM BatteryStatus"))
                {
                    foreach (ManagementObject obj in searcher.Get())
                    {
                        if (obj["RemainingCapacity"] != null)
                            snap.RemainingMWh = Convert.ToInt32(obj["RemainingCapacity"]);
                        if (obj["Voltage"] != null)
                            snap.VoltageMv = Convert.ToInt32(obj["Voltage"]);
                        if (obj["PowerOnline"] != null)
                            snap.PowerOnline = Convert.ToBoolean(obj["PowerOnline"]);
                        if (obj["Charging"] != null)
                            snap.Charging = Convert.ToBoolean(obj["Charging"]);
                        if (obj["Discharging"] != null)
                            snap.Discharging = Convert.ToBoolean(obj["Discharging"]);

                        double dischargeMw = obj["DischargeRate"] != null ? Convert.ToDouble(obj["DischargeRate"]) : 0.0;
                        double chargeMw = obj["ChargeRate"] != null ? Convert.ToDouble(obj["ChargeRate"]) : 0.0;
                        snap.PowerWatts = Math.Round((snap.PowerOnline && chargeMw > 0 ? chargeMw : dischargeMw) / 1000.0, 1);
                        break;
                    }
                }
            }
            catch
            {
            }

            return snap;
        }
    }
}
