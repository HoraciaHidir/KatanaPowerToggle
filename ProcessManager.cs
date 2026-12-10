using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Management;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace KatanaPowerToggle
{
    public class ProcInfo
    {
        public int Pid { get; set; }
        public int ParentPid { get; set; }
        public string Name { get; set; }
        public string BaseName { get; set; }
        public string ExecutablePath { get; set; }
        public string CommandLine { get; set; }
    }

    public class CleanupPlan
    {
        public HashSet<int> ProtectedPids { get; set; }
        public List<ProcInfo> TargetsToKill { get; set; }

        public CleanupPlan()
        {
            ProtectedPids = new HashSet<int>();
            TargetsToKill = new List<ProcInfo>();
        }
    }

    public class CleanupResult
    {
        public int ClosedCount { get; set; }
        public double FreedApproxMB { get; set; }
        public List<string> ClosedNames { get; set; }
        public int LoggedForRelaunchCount { get; set; }
        public List<string> LoggedAppNames { get; set; }

        public CleanupResult()
        {
            ClosedNames = new List<string>();
            LoggedAppNames = new List<string>();
        }
    }

    public class RelaunchResult
    {
        public int LaunchedCount { get; set; }
        public List<string> LaunchedNames { get; set; }
        public List<string> SkippedNames { get; set; }
        public List<string> FailedNames { get; set; }

        public RelaunchResult()
        {
            LaunchedNames = new List<string>();
            SkippedNames = new List<string>();
            FailedNames = new List<string>();
        }
    }

    public static class ProcessManager
    {
        private const uint PROCESS_QUERY_INFORMATION = 0x0400;
        private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
        private const uint TOKEN_ASSIGN_PRIMARY = 0x0001;
        private const uint TOKEN_DUPLICATE = 0x0002;
        private const uint TOKEN_QUERY = 0x0008;
        private const uint TOKEN_ADJUST_DEFAULT = 0x0080;
        private const uint TOKEN_ADJUST_SESSIONID = 0x0100;
        private const int SecurityImpersonation = 2;
        private const int TokenPrimary = 1;
        private const uint LOGON_WITH_PROFILE = 0x00000001;
        private const uint NORMAL_PRIORITY_CLASS = 0x00000020;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct STARTUPINFO
        {
            public int cb;
            public string lpReserved;
            public string lpDesktop;
            public string lpTitle;
            public int dwX;
            public int dwY;
            public int dwXSize;
            public int dwYSize;
            public int dwXCountChars;
            public int dwYCountChars;
            public int dwFillAttribute;
            public int dwFlags;
            public short wShowWindow;
            public short cbReserved2;
            public IntPtr lpReserved2;
            public IntPtr hStdInput;
            public IntPtr hStdOutput;
            public IntPtr hStdError;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PROCESS_INFORMATION
        {
            public IntPtr hProcess;
            public IntPtr hThread;
            public int dwProcessId;
            public int dwThreadId;
        }

        [ComImport, Guid("6D5140C1-7436-11CE-8034-00AA006009FA"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IServiceProvider
        {
            [PreserveSig]
            int QueryService(ref Guid guidService, ref Guid riid, [MarshalAs(UnmanagedType.Interface)] out object ppvObject);
        }

        [ComImport, Guid("000214E2-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IShellBrowser
        {
            void GetWindow(out IntPtr phwnd);
            void ContextSensitiveHelp(bool fEnterMode);
            void InsertMenusSB(IntPtr hmenuShared, IntPtr lpMenuWidths);
            void SetMenuSB(IntPtr hmenuShared, IntPtr holemenuRes, IntPtr hwndActiveObject);
            void RemoveMenusSB(IntPtr hmenuShared);
            void SetStatusTextSB(IntPtr pszStatusText);
            void EnableModelessSB(bool fEnable);
            void TranslateAcceleratorSB(IntPtr pmsg, ushort wID);
            void BrowseObject(IntPtr pidl, uint wFlags);
            void GetViewStateStream(uint grfMode, out IntPtr ppStrm);
            void GetControlWindow(uint id, out IntPtr lphwnd);
            void SendControlMsg(uint id, uint uMsg, IntPtr wParam, IntPtr lParam, out IntPtr pret);
            [PreserveSig]
            int QueryActiveShellView([MarshalAs(UnmanagedType.Interface)] out IShellView ppshv);
        }

        [ComImport, Guid("000214E3-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IShellView
        {
            void GetWindow(out IntPtr phwnd);
            void ContextSensitiveHelp(bool fEnterMode);
            void TranslateAccelerator(IntPtr pmsg);
            void EnableModeless(bool fEnable);
            void UIActivate(uint uState);
            void Refresh();
            void CreateViewWindow(IntPtr psvPrevious, IntPtr pfs, IntPtr psb, IntPtr prcView, out IntPtr phWnd);
            void DestroyViewWindow();
            void GetCurrentInfo(IntPtr pfs);
            void AddPropertySheetPages(uint dwReserved, IntPtr pfn, IntPtr lparam);
            void SaveViewState();
            void SelectItem(IntPtr pidlItem, uint uFlags);
            [PreserveSig]
            int GetItemObject(uint uItem, ref Guid riid, [MarshalAs(UnmanagedType.Interface)] out object ppv);
        }

        [DllImport("user32.dll")]
        private static extern IntPtr GetShellWindow();

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out int lpdwProcessId);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, int dwProcessId);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetApplicationUserModelId(IntPtr hProcess, ref uint applicationUserModelIdLength, StringBuilder applicationUserModelId);

        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool OpenProcessToken(IntPtr ProcessHandle, uint DesiredAccess, out IntPtr TokenHandle);

        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool DuplicateTokenEx(
            IntPtr hExistingToken,
            uint dwDesiredAccess,
            IntPtr lpTokenAttributes,
            int ImpersonationLevel,
            int TokenType,
            out IntPtr phNewToken);

        [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool CreateProcessWithTokenW(
            IntPtr hToken,
            uint dwLogonFlags,
            string lpApplicationName,
            string lpCommandLine,
            uint dwCreationFlags,
            IntPtr lpEnvironment,
            string lpCurrentDirectory,
            ref STARTUPINFO lpStartupInfo,
            out PROCESS_INFORMATION lpProcessInformation);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr hObject);

        public static string NormalizeName(string name)
        {
            if (string.IsNullOrEmpty(name)) return "";
            string trimmed = name.Trim();
            if (trimmed.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                return trimmed.Substring(0, trimmed.Length - 4);
            }
            return trimmed;
        }

        public static string TryGetUwpAumid(int pid)
        {
            if (pid <= 0) return "";
            IntPtr hProc = IntPtr.Zero;
            try
            {
                hProc = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
                if (hProc == IntPtr.Zero) return "";
                uint len = 256;
                StringBuilder sb = new StringBuilder((int)len);
                int rc = GetApplicationUserModelId(hProc, ref len, sb);
                if (rc == 0)
                {
                    return sb.ToString();
                }
                if (rc == 122 && len > 0 && len <= 1024)
                {
                    sb = new StringBuilder((int)len);
                    rc = GetApplicationUserModelId(hProc, ref len, sb);
                    if (rc == 0) return sb.ToString();
                }
            }
            catch
            {
            }
            finally
            {
                if (hProc != IntPtr.Zero) CloseHandle(hProc);
            }
            return "";
        }

        public static List<ProcInfo> GetProcessSnapshot()
        {
            List<ProcInfo> list = new List<ProcInfo>();
            try
            {
                using (ManagementObjectSearcher searcher = new ManagementObjectSearcher(
                    "SELECT ProcessId, ParentProcessId, Name, ExecutablePath, CommandLine FROM Win32_Process"))
                {
                    using (ManagementObjectCollection results = searcher.Get())
                    {
                        foreach (ManagementObject obj in results)
                        {
                            try
                            {
                                ProcInfo info = new ProcInfo();
                                info.Pid = Convert.ToInt32(obj["ProcessId"]);
                                info.ParentPid = Convert.ToInt32(obj["ParentProcessId"]);
                                object nObj = obj["Name"];
                                info.Name = nObj != null ? nObj.ToString() : "";
                                info.BaseName = NormalizeName(info.Name);
                                object eObj = obj["ExecutablePath"];
                                info.ExecutablePath = eObj != null ? eObj.ToString() : "";
                                object cObj = obj["CommandLine"];
                                info.CommandLine = cObj != null ? cObj.ToString() : "";
                                list.Add(info);
                            }
                            catch
                            {
                            }
                        }
                    }
                }
            }
            catch
            {
            }
            return list;
        }

        public static HashSet<int> BuildProtectedPidSet(AppConfig cfg, List<ProcInfo> allProcs)
        {
            HashSet<int> protectedPids = new HashSet<int>();
            protectedPids.Add(Process.GetCurrentProcess().Id);

            Dictionary<int, List<int>> childrenMap = new Dictionary<int, List<int>>();
            for (int i = 0; i < allProcs.Count; i++)
            {
                ProcInfo p = allProcs[i];
                List<int> children;
                if (!childrenMap.TryGetValue(p.ParentPid, out children))
                {
                    children = new List<int>();
                    childrenMap[p.ParentPid] = children;
                }
                children.Add(p.Pid);
            }

            Queue<int> ancestorQueue = new Queue<int>();
            for (int i = 0; i < allProcs.Count; i++)
            {
                ProcInfo p = allProcs[i];
                if (MatchesAnyIgnoreCase(p.BaseName, cfg.ProtectedProcesses))
                {
                    protectedPids.Add(p.Pid);
                }
                if (MatchesAnyIgnoreCase(p.BaseName, cfg.ProtectedAncestors))
                {
                    if (protectedPids.Add(p.Pid) || !ancestorQueue.Contains(p.Pid))
                    {
                        ancestorQueue.Enqueue(p.Pid);
                    }
                }
            }

            HashSet<int> visitedAncestors = new HashSet<int>();
            while (ancestorQueue.Count > 0)
            {
                int current = ancestorQueue.Dequeue();
                if (!visitedAncestors.Add(current)) continue;
                protectedPids.Add(current);

                List<int> kids;
                if (childrenMap.TryGetValue(current, out kids))
                {
                    for (int k = 0; k < kids.Count; k++)
                    {
                        int kidPid = kids[k];
                        protectedPids.Add(kidPid);
                        if (!visitedAncestors.Contains(kidPid))
                        {
                            ancestorQueue.Enqueue(kidPid);
                        }
                    }
                }
            }

            return protectedPids;
        }

        public static CleanupPlan PlanBatteryCleanup(AppConfig cfg)
        {
            List<ProcInfo> allProcs = GetProcessSnapshot();
            HashSet<int> protectedPids = BuildProtectedPidSet(cfg, allProcs);
            CleanupPlan plan = new CleanupPlan();
            plan.ProtectedPids = protectedPids;

            HashSet<int> queuedPids = new HashSet<int>();

            if (cfg.KillProcesses != null)
            {
                for (int k = 0; k < cfg.KillProcesses.Count; k++)
                {
                    string targetName = NormalizeName(cfg.KillProcesses[k]);
                    if (string.IsNullOrEmpty(targetName)) continue;

                    for (int i = 0; i < allProcs.Count; i++)
                    {
                        ProcInfo p = allProcs[i];
                        if (protectedPids.Contains(p.Pid) || queuedPids.Contains(p.Pid)) continue;
                        if (string.Equals(p.BaseName, targetName, StringComparison.OrdinalIgnoreCase))
                        {
                            queuedPids.Add(p.Pid);
                            plan.TargetsToKill.Add(p);
                        }
                    }
                }
            }

            if (cfg.KillPythonScriptsMatching != null && cfg.KillPythonScriptsMatching.Count > 0)
            {
                for (int i = 0; i < allProcs.Count; i++)
                {
                    ProcInfo p = allProcs[i];
                    if (protectedPids.Contains(p.Pid) || queuedPids.Contains(p.Pid)) continue;
                    if (!string.Equals(p.BaseName, "pythonw", StringComparison.OrdinalIgnoreCase) &&
                        !string.Equals(p.BaseName, "python", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                    if (string.IsNullOrEmpty(p.CommandLine)) continue;

                    for (int s = 0; s < cfg.KillPythonScriptsMatching.Count; s++)
                    {
                        string pattern = cfg.KillPythonScriptsMatching[s];
                        if (!string.IsNullOrEmpty(pattern) &&
                            p.CommandLine.IndexOf(pattern, StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            queuedPids.Add(p.Pid);
                            plan.TargetsToKill.Add(p);
                            break;
                        }
                    }
                }
            }

            return plan;
        }

        public static List<ClosedAppRecord> ExtractClosedAppRecords(AppConfig cfg, List<ProcInfo> targetsToKill)
        {
            List<ClosedAppRecord> records = new List<ClosedAppRecord>();
            if (targetsToKill == null || targetsToKill.Count == 0) return records;

            HashSet<int> targetPidSet = new HashSet<int>();
            HashSet<string> targetBaseNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < targetsToKill.Count; i++)
            {
                targetPidSet.Add(targetsToKill[i].Pid);
                if (!string.IsNullOrEmpty(targetsToKill[i].BaseName))
                {
                    targetBaseNames.Add(targetsToKill[i].BaseName);
                }
            }

            Dictionary<string, List<ProcInfo>> regularGroups = new Dictionary<string, List<ProcInfo>>(StringComparer.OrdinalIgnoreCase);
            List<string> regularOrder = new List<string>();
            List<ProcInfo> pythonTargets = new List<ProcInfo>();

            for (int i = 0; i < targetsToKill.Count; i++)
            {
                ProcInfo p = targetsToKill[i];
                if (string.IsNullOrEmpty(p.BaseName)) continue;

                if (string.Equals(p.BaseName, "pythonw", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(p.BaseName, "python", StringComparison.OrdinalIgnoreCase))
                {
                    pythonTargets.Add(p);
                    continue;
                }

                if (cfg != null && MatchesAnyIgnoreCase(p.BaseName, cfg.SkipAutoRelaunchProcesses))
                {
                    continue;
                }

                if (string.Equals(p.BaseName, "ollama", StringComparison.OrdinalIgnoreCase) &&
                    targetBaseNames.Contains("ollama app"))
                {
                    continue;
                }

                List<ProcInfo> grp;
                if (!regularGroups.TryGetValue(p.BaseName, out grp))
                {
                    grp = new List<ProcInfo>();
                    regularGroups[p.BaseName] = grp;
                    regularOrder.Add(p.BaseName);
                }
                grp.Add(p);
            }

            for (int i = 0; i < regularOrder.Count; i++)
            {
                string key = regularOrder[i];
                List<ProcInfo> grp = regularGroups[key];
                ProcInfo rep = PickRepresentative(grp);
                if (rep == null) continue;

                string aumid = TryGetUwpAumid(rep.Pid);
                if (!string.IsNullOrEmpty(aumid))
                {
                    ClosedAppRecord uwpRec = new ClosedAppRecord();
                    uwpRec.DisplayName = rep.BaseName;
                    uwpRec.LaunchKind = "ShellApp";
                    uwpRec.Executable = @"shell:AppsFolder\" + aumid;
                    uwpRec.Arguments = "";
                    uwpRec.WorkingDirectory = "";
                    uwpRec.CheckProcessName = rep.BaseName;
                    uwpRec.CheckCommandLineContains = "";
                    records.Add(uwpRec);
                    continue;
                }

                if (!string.IsNullOrEmpty(rep.ExecutablePath) && File.Exists(rep.ExecutablePath))
                {
                    ClosedAppRecord exeRec = new ClosedAppRecord();
                    exeRec.DisplayName = rep.BaseName;
                    exeRec.LaunchKind = "Exe";
                    exeRec.Executable = rep.ExecutablePath;
                    exeRec.Arguments = DetermineCleanRelaunchArgs(rep);
                    exeRec.WorkingDirectory = Path.GetDirectoryName(rep.ExecutablePath) ?? "";
                    exeRec.CheckProcessName = rep.BaseName;
                    exeRec.CheckCommandLineContains = "";
                    records.Add(exeRec);
                }
            }

            HashSet<string> seenPyScripts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < pythonTargets.Count; i++)
            {
                ProcInfo p = pythonTargets[i];
                if (targetPidSet.Contains(p.ParentPid)) continue;
                if (string.IsNullOrEmpty(p.ExecutablePath) || !File.Exists(p.ExecutablePath)) continue;

                string matchedPattern = FindMatchedPythonPattern(p.CommandLine, cfg);
                string scriptArgs = ExtractArgumentsAfterExecutable(p.CommandLine);
                if (string.IsNullOrEmpty(scriptArgs)) continue;

                string pyKey = string.IsNullOrEmpty(matchedPattern) ? scriptArgs : matchedPattern;
                if (!seenPyScripts.Add(pyKey)) continue;

                ClosedAppRecord pyRec = new ClosedAppRecord();
                pyRec.DisplayName = string.IsNullOrEmpty(matchedPattern) ? p.BaseName : matchedPattern;
                pyRec.LaunchKind = "Exe";
                pyRec.Executable = p.ExecutablePath;
                pyRec.Arguments = scriptArgs;
                pyRec.WorkingDirectory = Path.GetDirectoryName(p.ExecutablePath) ?? "";
                pyRec.CheckProcessName = p.BaseName;
                pyRec.CheckCommandLineContains = matchedPattern;
                records.Add(pyRec);
            }

            return records;
        }

        private static ProcInfo PickRepresentative(List<ProcInfo> grp)
        {
            if (grp == null || grp.Count == 0) return null;
            for (int i = 0; i < grp.Count; i++)
            {
                ProcInfo p = grp[i];
                bool hasChildType = !string.IsNullOrEmpty(p.CommandLine) &&
                    p.CommandLine.IndexOf("--type=", StringComparison.OrdinalIgnoreCase) >= 0;
                if (!hasChildType && !string.IsNullOrEmpty(p.ExecutablePath))
                {
                    return p;
                }
            }
            for (int i = 0; i < grp.Count; i++)
            {
                if (!string.IsNullOrEmpty(grp[i].ExecutablePath)) return grp[i];
            }
            return grp[0];
        }

        private static string DetermineCleanRelaunchArgs(ProcInfo rep)
        {
            string cmd = rep.CommandLine ?? "";
            if (string.Equals(rep.BaseName, "steam", StringComparison.OrdinalIgnoreCase) &&
                cmd.IndexOf("-silent", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return "-silent";
            }
            if (string.Equals(rep.BaseName, "IDMan", StringComparison.OrdinalIgnoreCase) &&
                cmd.IndexOf("/onboot", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return "/onboot";
            }
            if (string.Equals(rep.BaseName, "Spotify", StringComparison.OrdinalIgnoreCase) &&
                cmd.IndexOf("--minimized", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return "--minimized";
            }
            if (string.Equals(rep.BaseName, "ollama", StringComparison.OrdinalIgnoreCase))
            {
                return "serve";
            }
            return "";
        }

        private static string FindMatchedPythonPattern(string cmdLine, AppConfig cfg)
        {
            if (string.IsNullOrEmpty(cmdLine) || cfg == null || cfg.KillPythonScriptsMatching == null) return "";
            for (int i = 0; i < cfg.KillPythonScriptsMatching.Count; i++)
            {
                string pat = cfg.KillPythonScriptsMatching[i];
                if (!string.IsNullOrEmpty(pat) && cmdLine.IndexOf(pat, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return pat;
                }
            }
            return "";
        }

        public static string ExtractArgumentsAfterExecutable(string commandLine)
        {
            if (string.IsNullOrEmpty(commandLine)) return "";
            string s = commandLine.TrimStart();
            if (s.Length == 0) return "";

            int idx = 0;
            if (s[0] == '"')
            {
                int endQuote = s.IndexOf('"', 1);
                if (endQuote < 0) return "";
                idx = endQuote + 1;
            }
            else
            {
                int spaceIdx = s.IndexOf(' ');
                if (spaceIdx < 0) return "";
                idx = spaceIdx + 1;
            }

            if (idx >= s.Length) return "";
            return s.Substring(idx).Trim();
        }

        public static CleanupResult CleanBackgroundApps(AppConfig cfg)
        {
            return CleanBackgroundApps(cfg, null, null);
        }

        public static CleanupResult CleanBackgroundApps(AppConfig cfg, string sessionPath, string logPath)
        {
            CleanupPlan plan = PlanBatteryCleanup(cfg);
            List<ClosedAppRecord> records = ExtractClosedAppRecords(cfg, plan.TargetsToKill);

            CleanupResult result = new CleanupResult();
            HashSet<string> uniqueNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            // Try closing main Chrome window gracefully first so tabs are preserved cleanly
            for (int i = 0; i < plan.TargetsToKill.Count; i++)
            {
                ProcInfo target = plan.TargetsToKill[i];
                if (!string.Equals(target.BaseName, "chrome", StringComparison.OrdinalIgnoreCase)) continue;
                try
                {
                    using (Process proc = Process.GetProcessById(target.Pid))
                    {
                        if (proc.MainWindowHandle != IntPtr.Zero)
                        {
                            proc.CloseMainWindow();
                            proc.WaitForExit(1000);
                        }
                    }
                }
                catch
                {
                }
            }

            for (int i = 0; i < plan.TargetsToKill.Count; i++)
            {
                ProcInfo target = plan.TargetsToKill[i];
                try
                {
                    using (Process proc = Process.GetProcessById(target.Pid))
                    {
                        if (proc.HasExited)
                        {
                            result.ClosedCount++;
                            if (uniqueNames.Add(target.BaseName)) result.ClosedNames.Add(target.BaseName);
                            continue;
                        }
                        double mb = proc.WorkingSet64 / (1024.0 * 1024.0);
                        proc.Kill();
                        proc.WaitForExit(1500);
                        result.ClosedCount++;
                        result.FreedApproxMB += mb;
                        if (uniqueNames.Add(target.BaseName))
                        {
                            result.ClosedNames.Add(target.BaseName);
                        }
                    }
                }
                catch
                {
                }
            }

            if (!string.IsNullOrEmpty(sessionPath) && records.Count > 0)
            {
                SessionStore.MergeAndSave(sessionPath, records);
            }

            result.LoggedForRelaunchCount = records.Count;
            for (int i = 0; i < records.Count; i++)
            {
                result.LoggedAppNames.Add(records[i].DisplayName);
            }

            if (!string.IsNullOrEmpty(logPath))
            {
                string namesSummary = records.Count > 0 ? string.Join(", ", result.LoggedAppNames.ToArray()) : "yok";
                SessionStore.AppendLog(
                    logPath,
                    string.Format("PİL MODU: {0} süreç kapatıldı (~{1:0} MB). Geri açılmak üzere kaydedilen ({2}): {3}",
                        result.ClosedCount, result.FreedApproxMB, records.Count, namesSummary));
            }

            return result;
        }

        public static RelaunchResult RelaunchFromSessionAndConfig(AppConfig cfg, string sessionPath, string logPath)
        {
            RelaunchResult result = new RelaunchResult();
            List<ClosedAppRecord> queue = new List<ClosedAppRecord>();
            HashSet<string> dedupe = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            ClosedAppSession session = SessionStore.LoadSession(sessionPath);
            if (session != null && session.Apps != null)
            {
                for (int i = 0; i < session.Apps.Count; i++)
                {
                    ClosedAppRecord r = session.Apps[i];
                    if (r == null || string.IsNullOrEmpty(r.Executable)) continue;
                    string key = SessionStore.BuildDedupeKey(r);
                    if (dedupe.Add(key))
                    {
                        queue.Add(r);
                    }
                }
            }

            if (cfg != null && cfg.AppsToRelaunchOnAc != null)
            {
                for (int i = 0; i < cfg.AppsToRelaunchOnAc.Count; i++)
                {
                    RelaunchAppEntry entry = cfg.AppsToRelaunchOnAc[i];
                    if (entry == null || string.IsNullOrEmpty(entry.Executable)) continue;
                    ClosedAppRecord r = new ClosedAppRecord();
                    r.DisplayName = string.IsNullOrEmpty(entry.Name) ? Path.GetFileNameWithoutExtension(entry.Executable) : entry.Name;
                    r.LaunchKind = entry.Executable.StartsWith("shell:", StringComparison.OrdinalIgnoreCase) ? "ShellApp" : "Exe";
                    r.Executable = entry.Executable;
                    r.Arguments = entry.Arguments ?? "";
                    r.WorkingDirectory = r.LaunchKind == "Exe" ? (Path.GetDirectoryName(entry.Executable) ?? "") : "";
                    r.CheckProcessName = entry.CheckProcessName ?? "";
                    r.CheckCommandLineContains = entry.CheckCommandLineContains ?? "";

                    string key = SessionStore.BuildDedupeKey(r);
                    if (dedupe.Add(key))
                    {
                        queue.Add(r);
                    }
                }
            }

            if (queue.Count == 0)
            {
                if (!string.IsNullOrEmpty(logPath))
                {
                    SessionStore.AppendLog(logPath, "PRİZ MODU: Geri açılacak kayıtlı uygulama yok.");
                }
                return result;
            }

            List<ProcInfo> allProcs = GetProcessSnapshot();
            List<ClosedAppRecord> failedRecords = new List<ClosedAppRecord>();

            for (int i = 0; i < queue.Count; i++)
            {
                ClosedAppRecord item = queue[i];
                bool isShellApp = string.Equals(item.LaunchKind, "ShellApp", StringComparison.OrdinalIgnoreCase) ||
                                  item.Executable.StartsWith("shell:", StringComparison.OrdinalIgnoreCase);

                if (IsRecordRunning(item, allProcs))
                {
                    result.SkippedNames.Add(item.DisplayName);
                    continue;
                }

                if (!isShellApp && !File.Exists(item.Executable))
                {
                    result.SkippedNames.Add(item.DisplayName);
                    continue;
                }

                bool launched = StartUnelevated(item.Executable, item.Arguments, item.WorkingDirectory, isShellApp);
                if (launched)
                {
                    result.LaunchedCount++;
                    result.LaunchedNames.Add(item.DisplayName);
                    Thread.Sleep(150);
                }
                else
                {
                    result.FailedNames.Add(item.DisplayName);
                    failedRecords.Add(item);
                }
            }

            if (!string.IsNullOrEmpty(sessionPath))
            {
                if (failedRecords.Count == 0)
                {
                    SessionStore.ClearSession(sessionPath);
                }
                else
                {
                    ClosedAppSession remaining = new ClosedAppSession();
                    remaining.SavedAtUtc = DateTime.UtcNow.ToString("o");
                    remaining.Apps = failedRecords;
                    SessionStore.SaveSession(sessionPath, remaining);
                }
            }

            if (!string.IsNullOrEmpty(logPath))
            {
                string launchedText = result.LaunchedNames.Count > 0 ? string.Join(", ", result.LaunchedNames.ToArray()) : "yok";
                string failedText = result.FailedNames.Count > 0 ? (" | Başarısız: " + string.Join(", ", result.FailedNames.ToArray())) : "";
                SessionStore.AppendLog(
                    logPath,
                    string.Format("PRİZ MODU: {0} uygulama başlatıldı ({1}), {2} zaten açıktı/atlandı{3}.",
                        result.LaunchedCount, launchedText, result.SkippedNames.Count, failedText));
            }

            return result;
        }

        private static bool IsRecordRunning(ClosedAppRecord rec, List<ProcInfo> allProcs)
        {
            string targetProc = NormalizeName(rec.CheckProcessName);
            for (int i = 0; i < allProcs.Count; i++)
            {
                ProcInfo p = allProcs[i];
                if (!string.IsNullOrEmpty(targetProc) &&
                    !string.Equals(p.BaseName, targetProc, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (!string.IsNullOrEmpty(rec.CheckCommandLineContains))
                {
                    if (!string.IsNullOrEmpty(p.CommandLine) &&
                        p.CommandLine.IndexOf(rec.CheckCommandLineContains, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        return true;
                    }
                }
                else if (!string.IsNullOrEmpty(targetProc))
                {
                    return true;
                }
            }
            return false;
        }

        private static bool StartUnelevated(string executablePath, string arguments, string workingDirectory, bool isShellApp)
        {
            if (StartViaExplorerCom(executablePath, arguments, workingDirectory))
            {
                return true;
            }

            if (isShellApp || string.IsNullOrEmpty(arguments))
            {
                try
                {
                    Process.Start("explorer.exe", string.Format("\"{0}\"", executablePath));
                    return true;
                }
                catch
                {
                }
            }

            if (StartViaShellToken(executablePath, arguments, workingDirectory))
            {
                return true;
            }

            if (!isShellApp)
            {
                try
                {
                    ProcessStartInfo fallback = new ProcessStartInfo();
                    fallback.FileName = executablePath;
                    fallback.Arguments = arguments ?? "";
                    if (!string.IsNullOrEmpty(workingDirectory) && Directory.Exists(workingDirectory))
                    {
                        fallback.WorkingDirectory = workingDirectory;
                    }
                    fallback.UseShellExecute = true;
                    Process.Start(fallback);
                    return true;
                }
                catch
                {
                }
            }

            return false;
        }

        private static bool StartViaExplorerCom(string executablePath, string arguments, string workingDirectory)
        {
            bool succeeded = false;
            Exception threadEx = null;

            Thread staThread = new Thread(delegate()
            {
                object shellWindowsObj = null;
                object desktopDispatch = null;
                IShellView shellView = null;
                object folderViewDual = null;
                object shellApp = null;

                try
                {
                    Type swType = Type.GetTypeFromCLSID(new Guid("9BA05972-F6A8-11CF-A442-00A0C90A8F39"));
                    if (swType == null) return;
                    shellWindowsObj = Activator.CreateInstance(swType);

                    object[] findArgs = new object[] { null, null, 8, 0, 1 }; // SWC_DESKTOP=8, SWFO_NEEDDISPATCH=1
                    ParameterModifier pMod = new ParameterModifier(5);
                    pMod[3] = true; // out pHWND
                    ParameterModifier[] mods = new ParameterModifier[] { pMod };

                    desktopDispatch = swType.InvokeMember(
                        "FindWindowSW",
                        BindingFlags.InvokeMethod,
                        null,
                        shellWindowsObj,
                        findArgs,
                        mods,
                        null,
                        null);
                    if (desktopDispatch == null) return;

                    IServiceProvider sp = desktopDispatch as IServiceProvider;
                    if (sp == null) return;

                    Guid sidTopLevel = new Guid("4C96BE40-915C-11CF-99D3-00AA004AE837");
                    Guid iidShellBrowser = new Guid("000214E2-0000-0000-C000-000000000046");
                    object browserObj;
                    if (sp.QueryService(ref sidTopLevel, ref iidShellBrowser, out browserObj) != 0 || browserObj == null) return;

                    IShellBrowser sb = browserObj as IShellBrowser;
                    if (sb == null) return;
                    if (sb.QueryActiveShellView(out shellView) != 0 || shellView == null) return;

                    Guid iidDispatch = new Guid("00020400-0000-0000-C000-000000000046");
                    if (shellView.GetItemObject(0, ref iidDispatch, out folderViewDual) != 0 || folderViewDual == null) return;

                    shellApp = folderViewDual.GetType().InvokeMember(
                        "Application",
                        BindingFlags.GetProperty,
                        null,
                        folderViewDual,
                        null);
                    if (shellApp == null) return;

                    shellApp.GetType().InvokeMember(
                        "ShellExecute",
                        BindingFlags.InvokeMethod,
                        null,
                        shellApp,
                        new object[]
                        {
                            executablePath,
                            arguments ?? "",
                            workingDirectory ?? "",
                            "open",
                            1
                        });
                    succeeded = true;
                }
                catch (Exception ex)
                {
                    threadEx = ex;
                }
                finally
                {
                    if (shellApp != null && Marshal.IsComObject(shellApp)) Marshal.ReleaseComObject(shellApp);
                    if (folderViewDual != null && Marshal.IsComObject(folderViewDual)) Marshal.ReleaseComObject(folderViewDual);
                    if (shellView != null && Marshal.IsComObject(shellView)) Marshal.ReleaseComObject(shellView);
                    if (desktopDispatch != null && Marshal.IsComObject(desktopDispatch)) Marshal.ReleaseComObject(desktopDispatch);
                    if (shellWindowsObj != null && Marshal.IsComObject(shellWindowsObj)) Marshal.ReleaseComObject(shellWindowsObj);
                }
            });

            staThread.SetApartmentState(ApartmentState.STA);
            staThread.IsBackground = true;
            staThread.Start();
            staThread.Join(5000);

            return succeeded && threadEx == null;
        }

        private static bool StartViaShellToken(string executablePath, string arguments, string workingDirectory)
        {
            IntPtr hShellProcess = IntPtr.Zero;
            IntPtr hShellToken = IntPtr.Zero;
            IntPtr hPrimaryToken = IntPtr.Zero;

            try
            {
                IntPtr shellHwnd = GetShellWindow();
                if (shellHwnd == IntPtr.Zero) return false;

                int shellPid = 0;
                GetWindowThreadProcessId(shellHwnd, out shellPid);
                if (shellPid <= 0) return false;

                hShellProcess = OpenProcess(PROCESS_QUERY_INFORMATION, false, shellPid);
                if (hShellProcess == IntPtr.Zero) return false;

                if (!OpenProcessToken(hShellProcess, TOKEN_DUPLICATE | TOKEN_QUERY, out hShellToken)) return false;

                uint access = TOKEN_ASSIGN_PRIMARY | TOKEN_DUPLICATE | TOKEN_QUERY | TOKEN_ADJUST_DEFAULT | TOKEN_ADJUST_SESSIONID;
                if (!DuplicateTokenEx(
                    hShellToken,
                    access,
                    IntPtr.Zero,
                    SecurityImpersonation,
                    TokenPrimary,
                    out hPrimaryToken))
                {
                    return false;
                }

                string cmdLine = string.IsNullOrEmpty(arguments)
                    ? string.Format("\"{0}\"", executablePath)
                    : string.Format("\"{0}\" {1}", executablePath, arguments);

                string workDir = !string.IsNullOrEmpty(workingDirectory)
                    ? workingDirectory
                    : Path.GetDirectoryName(executablePath);

                STARTUPINFO si = new STARTUPINFO();
                si.cb = Marshal.SizeOf(typeof(STARTUPINFO));
                PROCESS_INFORMATION pi = new PROCESS_INFORMATION();

                if (CreateProcessWithTokenW(
                    hPrimaryToken,
                    LOGON_WITH_PROFILE,
                    executablePath,
                    cmdLine,
                    NORMAL_PRIORITY_CLASS,
                    IntPtr.Zero,
                    workDir,
                    ref si,
                    out pi))
                {
                    if (pi.hProcess != IntPtr.Zero) CloseHandle(pi.hProcess);
                    if (pi.hThread != IntPtr.Zero) CloseHandle(pi.hThread);
                    return true;
                }
            }
            catch
            {
            }
            finally
            {
                if (hPrimaryToken != IntPtr.Zero) CloseHandle(hPrimaryToken);
                if (hShellToken != IntPtr.Zero) CloseHandle(hShellToken);
                if (hShellProcess != IntPtr.Zero) CloseHandle(hShellProcess);
            }

            return false;
        }

        private static bool MatchesAnyIgnoreCase(string value, List<string> candidates)
        {
            if (string.IsNullOrEmpty(value) || candidates == null) return false;
            for (int i = 0; i < candidates.Count; i++)
            {
                if (string.Equals(value, NormalizeName(candidates[i]), StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }
    }
}
