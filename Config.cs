using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace KatanaPowerToggle
{
    public class RelaunchAppEntry
    {
        public string Name { get; set; }
        public string Executable { get; set; }
        public string Arguments { get; set; }
        public string CheckProcessName { get; set; }
        public string CheckCommandLineContains { get; set; }

        public RelaunchAppEntry()
        {
            Name = "";
            Executable = "";
            Arguments = "";
            CheckProcessName = "";
            CheckCommandLineContains = "";
        }
    }

    public class AppConfig
    {
        public int BatteryRefreshRate { get; set; }
        public int AcRefreshRate { get; set; }
        public bool AutoSwitchEnabled { get; set; }
        public int AutoSwitchDebounceSeconds { get; set; }
        public string GpuInstanceId { get; set; }
        public List<string> ServicesToPauseOnBattery { get; set; }
        public List<string> KillProcesses { get; set; }
        public List<string> KillPythonScriptsMatching { get; set; }
        public List<string> SkipAutoRelaunchProcesses { get; set; }
        public List<string> ProtectedProcesses { get; set; }
        public List<string> ProtectedAncestors { get; set; }
        public List<RelaunchAppEntry> AppsToRelaunchOnAc { get; set; }

        public AppConfig()
        {
            BatteryRefreshRate = 60;
            AcRefreshRate = 144;
            AutoSwitchEnabled = false;
            AutoSwitchDebounceSeconds = 2;
            GpuInstanceId = "";
            ServicesToPauseOnBattery = new List<string>();
            KillProcesses = new List<string>();
            KillPythonScriptsMatching = new List<string>();
            SkipAutoRelaunchProcesses = null;
            ProtectedProcesses = new List<string>();
            ProtectedAncestors = new List<string>();
            AppsToRelaunchOnAc = new List<RelaunchAppEntry>();
        }

        public static AppConfig CreateDefault()
        {
            AppConfig cfg = new AppConfig();
            cfg.BatteryRefreshRate = 60;
            cfg.AcRefreshRate = 144;
            cfg.AutoSwitchEnabled = false;
            cfg.AutoSwitchDebounceSeconds = 2;
            cfg.GpuInstanceId = "";

            cfg.ServicesToPauseOnBattery = new List<string>
            {
                "NvContainerLocalSystem",
                "MSI_Companion_Service"
            };

            cfg.KillProcesses = new List<string>
            {
                "Lively.Watchdog",
                "Lively",
                "mpv",
                "Spotify",
                "chrome",
                "WhatsApp.Root",
                "steam",
                "steamwebhelper",
                "EpicGamesLauncher",
                "Discord",
                "ollama app",
                "ollama",
                "IDMan",
                "NVIDIA Overlay",
                "nvsphelper64",
                "DCv2",
                "MSI_TraceFPS",
                "MSI_GamebarTool",
                "MSI_LAN_Manager_Tool",
                "IntelGraphicsSoftware.Overlay",
                "IntelGraphicsSoftware",
                "DSATray",
                "nearby_share",
                "PhoneExperienceHost",
                "CrossDeviceService",
                "CrossDeviceResume",
                "sldBgDwld",
                "sldworks_fs",
                "GeminiAppLauncher",
                "GeminiCrashpadHandler",
                "EPPCCMON"
            };

            cfg.KillPythonScriptsMatching = new List<string>();

            cfg.SkipAutoRelaunchProcesses = CreateDefaultSkipAutoRelaunch();

            cfg.ProtectedProcesses = new List<string>
            {
                "Antigravity",
                "language_server",
                "Cloudflare WARP",
                "explorer",
                "KatanaPowerToggle"
            };

            cfg.ProtectedAncestors = new List<string>
            {
                "Antigravity",
                "language_server"
            };

            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            cfg.AppsToRelaunchOnAc = new List<RelaunchAppEntry>
            {
                new RelaunchAppEntry
                {
                    Name = "Lively Wallpaper",
                    Executable = @"C:\Program Files\Lively Wallpaper\Lively.exe",
                    Arguments = "",
                    CheckProcessName = "Lively",
                    CheckCommandLineContains = ""
                },
                new RelaunchAppEntry
                {
                    Name = "Ollama",
                    Executable = Path.Combine(localAppData, @"Programs\Ollama\ollama app.exe"),
                    Arguments = "",
                    CheckProcessName = "ollama app",
                    CheckCommandLineContains = ""
                },
                new RelaunchAppEntry
                {
                    Name = "Internet Download Manager",
                    Executable = @"C:\Program Files (x86)\Internet Download Manager\IDMan.exe",
                    Arguments = "/onboot",
                    CheckProcessName = "IDMan",
                    CheckCommandLineContains = ""
                }
            };

            return cfg;
        }

        public static List<string> CreateDefaultSkipAutoRelaunch()
        {
            return new List<string>
            {
                "Lively.Watchdog",
                "mpv",
                "steamwebhelper",
                "NVIDIA Overlay",
                "nvsphelper64",
                "MSI_TraceFPS",
                "MSI_GamebarTool",
                "MSI_LAN_Manager_Tool",
                "GeminiCrashpadHandler",
                "sldBgDwld",
                "sldworks_fs",
                "EPPCCMON",
                "DSATray",
                "CrossDeviceService",
                "CrossDeviceResume",
                "PhoneExperienceHost",
                "IntelGraphicsSoftware.Overlay"
            };
        }
    }

    public static class ConfigManager
    {
        public static string GetConfigPath(string baseDirectory)
        {
            string dir = string.IsNullOrEmpty(baseDirectory) ? AppDomain.CurrentDomain.BaseDirectory : baseDirectory;
            return Path.Combine(dir, "config.json");
        }

        public static AppConfig LoadOrCreate(string configPath)
        {
            if (File.Exists(configPath))
            {
                try
                {
                    string json = File.ReadAllText(configPath, Encoding.UTF8);
                    JavaScriptSerializer ser = new JavaScriptSerializer();
                    ser.MaxJsonLength = 1048576;
                    AppConfig loaded = ser.Deserialize<AppConfig>(json);
                    if (loaded != null)
                    {
                        EnsureSafetyDefaults(loaded);
                        return loaded;
                    }
                }
                catch
                {
                }
            }

            AppConfig def = AppConfig.CreateDefault();
            Save(configPath, def);
            return def;
        }

        public static void Save(string configPath, AppConfig cfg)
        {
            JavaScriptSerializer ser = new JavaScriptSerializer();
            ser.MaxJsonLength = 1048576;
            string raw = ser.Serialize(cfg);
            string formatted = PrettyPrintJson(raw);
            File.WriteAllText(configPath, formatted, Encoding.UTF8);
        }

        private static void EnsureSafetyDefaults(AppConfig cfg)
        {
            if (cfg.BatteryRefreshRate <= 0) cfg.BatteryRefreshRate = 60;
            if (cfg.AcRefreshRate <= 0) cfg.AcRefreshRate = 144;
            if (cfg.AutoSwitchDebounceSeconds <= 0) cfg.AutoSwitchDebounceSeconds = 2;
            if (cfg.ServicesToPauseOnBattery == null) cfg.ServicesToPauseOnBattery = new List<string>();
            if (cfg.KillProcesses == null) cfg.KillProcesses = new List<string>();
            if (cfg.KillPythonScriptsMatching == null) cfg.KillPythonScriptsMatching = new List<string>();
            if (cfg.SkipAutoRelaunchProcesses == null) cfg.SkipAutoRelaunchProcesses = AppConfig.CreateDefaultSkipAutoRelaunch();
            if (cfg.ProtectedProcesses == null) cfg.ProtectedProcesses = new List<string>();
            if (cfg.ProtectedAncestors == null) cfg.ProtectedAncestors = new List<string>();
            if (cfg.AppsToRelaunchOnAc == null) cfg.AppsToRelaunchOnAc = new List<RelaunchAppEntry>();

            string[] requiredProtected = new string[]
            {
                "Antigravity",
                "language_server",
                "Cloudflare WARP",
                "explorer",
                "KatanaPowerToggle"
            };
            for (int i = 0; i < requiredProtected.Length; i++)
            {
                AddIfMissingIgnoreCase(cfg.ProtectedProcesses, requiredProtected[i]);
            }
            AddIfMissingIgnoreCase(cfg.ProtectedAncestors, "Antigravity");
            AddIfMissingIgnoreCase(cfg.ProtectedAncestors, "language_server");
        }

        private static void AddIfMissingIgnoreCase(List<string> list, string value)
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (string.Equals(list[i], value, StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }
            }
            list.Add(value);
        }

        private static bool IsQuoteEscaped(string json, int quoteIndex)
        {
            int backslashes = 0;
            for (int j = quoteIndex - 1; j >= 0 && json[j] == '\\'; j--)
            {
                backslashes++;
            }
            return (backslashes % 2) == 1;
        }

        public static string PrettyPrintJson(string json)
        {
            StringBuilder sb = new StringBuilder();
            bool inQuotes = false;
            int indent = 0;
            for (int i = 0; i < json.Length; i++)
            {
                char ch = json[i];
                if (ch == '"' && !IsQuoteEscaped(json, i))
                {
                    inQuotes = !inQuotes;
                    sb.Append(ch);
                }
                else if (!inQuotes)
                {
                    if (ch == '{' || ch == '[')
                    {
                        sb.Append(ch);
                        if (i + 1 < json.Length && json[i + 1] != '}' && json[i + 1] != ']')
                        {
                            sb.AppendLine();
                            indent++;
                            sb.Append(new string(' ', indent * 2));
                        }
                    }
                    else if (ch == '}' || ch == ']')
                    {
                        if (i > 0 && json[i - 1] != '{' && json[i - 1] != '[')
                        {
                            sb.AppendLine();
                            indent--;
                            if (indent < 0) indent = 0;
                            sb.Append(new string(' ', indent * 2));
                        }
                        sb.Append(ch);
                    }
                    else if (ch == ',')
                    {
                        sb.Append(ch);
                        sb.AppendLine();
                        sb.Append(new string(' ', indent * 2));
                    }
                    else if (ch == ':')
                    {
                        sb.Append(": ");
                    }
                    else if (!char.IsWhiteSpace(ch))
                    {
                        sb.Append(ch);
                    }
                }
                else
                {
                    sb.Append(ch);
                }
            }
            sb.AppendLine();
            return sb.ToString();
        }
    }
}
