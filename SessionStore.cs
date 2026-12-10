using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace KatanaPowerToggle
{
    public class ClosedAppRecord
    {
        public string DisplayName { get; set; }
        public string LaunchKind { get; set; }
        public string Executable { get; set; }
        public string Arguments { get; set; }
        public string WorkingDirectory { get; set; }
        public string CheckProcessName { get; set; }
        public string CheckCommandLineContains { get; set; }

        public ClosedAppRecord()
        {
            DisplayName = "";
            LaunchKind = "Exe";
            Executable = "";
            Arguments = "";
            WorkingDirectory = "";
            CheckProcessName = "";
            CheckCommandLineContains = "";
        }
    }

    public class ClosedAppSession
    {
        public string SavedAtUtc { get; set; }
        public List<ClosedAppRecord> Apps { get; set; }

        public ClosedAppSession()
        {
            SavedAtUtc = "";
            Apps = new List<ClosedAppRecord>();
        }
    }

    public static class SessionStore
    {
        public static string GetSessionPath(string baseDirectory)
        {
            string dir = string.IsNullOrEmpty(baseDirectory) ? AppDomain.CurrentDomain.BaseDirectory : baseDirectory;
            return Path.Combine(dir, "closed_apps_session.json");
        }

        public static string GetLogPath(string baseDirectory)
        {
            string dir = string.IsNullOrEmpty(baseDirectory) ? AppDomain.CurrentDomain.BaseDirectory : baseDirectory;
            return Path.Combine(dir, "katana_power.log");
        }

        public static ClosedAppSession LoadSession(string sessionPath)
        {
            if (!string.IsNullOrEmpty(sessionPath) && File.Exists(sessionPath))
            {
                try
                {
                    string json = File.ReadAllText(sessionPath, Encoding.UTF8);
                    JavaScriptSerializer ser = new JavaScriptSerializer();
                    ser.MaxJsonLength = 1048576;
                    ClosedAppSession loaded = ser.Deserialize<ClosedAppSession>(json);
                    if (loaded != null)
                    {
                        if (loaded.Apps == null) loaded.Apps = new List<ClosedAppRecord>();
                        return loaded;
                    }
                }
                catch
                {
                }
            }
            return new ClosedAppSession();
        }

        public static void SaveSession(string sessionPath, ClosedAppSession session)
        {
            if (string.IsNullOrEmpty(sessionPath)) return;
            if (session == null) session = new ClosedAppSession();
            if (session.Apps == null) session.Apps = new List<ClosedAppRecord>();

            JavaScriptSerializer ser = new JavaScriptSerializer();
            ser.MaxJsonLength = 1048576;
            string raw = ser.Serialize(session);
            string formatted = ConfigManager.PrettyPrintJson(raw);
            File.WriteAllText(sessionPath, formatted, Encoding.UTF8);
        }

        public static int MergeAndSave(string sessionPath, List<ClosedAppRecord> newRecords)
        {
            ClosedAppSession session = LoadSession(sessionPath);
            if (newRecords == null || newRecords.Count == 0)
            {
                return session.Apps.Count;
            }

            HashSet<string> existingKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < session.Apps.Count; i++)
            {
                existingKeys.Add(BuildDedupeKey(session.Apps[i]));
            }

            for (int i = 0; i < newRecords.Count; i++)
            {
                ClosedAppRecord rec = newRecords[i];
                if (rec == null || string.IsNullOrEmpty(rec.Executable)) continue;
                string key = BuildDedupeKey(rec);
                if (existingKeys.Add(key))
                {
                    session.Apps.Add(rec);
                }
            }

            session.SavedAtUtc = DateTime.UtcNow.ToString("o");
            SaveSession(sessionPath, session);
            return session.Apps.Count;
        }

        public static void ClearSession(string sessionPath)
        {
            if (string.IsNullOrEmpty(sessionPath)) return;
            ClosedAppSession empty = new ClosedAppSession();
            empty.SavedAtUtc = DateTime.UtcNow.ToString("o");
            SaveSession(sessionPath, empty);
        }

        public static int GetPendingCount(string sessionPath)
        {
            try
            {
                ClosedAppSession s = LoadSession(sessionPath);
                return s.Apps != null ? s.Apps.Count : 0;
            }
            catch
            {
                return 0;
            }
        }

        public static void AppendLog(string logPath, string message)
        {
            if (string.IsNullOrEmpty(logPath) || string.IsNullOrEmpty(message)) return;
            try
            {
                string line = string.Format("[{0}] {1}{2}",
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                    message,
                    Environment.NewLine);
                File.AppendAllText(logPath, line, Encoding.UTF8);
            }
            catch
            {
            }
        }

        public static string BuildDedupeKey(ClosedAppRecord rec)
        {
            if (rec == null) return "";
            string kind = rec.LaunchKind ?? "Exe";
            string checkProc = (rec.CheckProcessName ?? rec.DisplayName ?? "").Trim();
            string exe = (rec.Executable ?? "").Trim();
            string args = (rec.Arguments ?? "").Trim();
            if (!string.IsNullOrEmpty(exe))
            {
                return string.Format("{0}|{1}|{2}|{3}", kind, checkProc, exe, args);
            }
            return string.Format("{0}|{1}|{2}",
                kind,
                checkProc,
                (rec.CheckCommandLineContains ?? "").Trim());
        }
    }
}
