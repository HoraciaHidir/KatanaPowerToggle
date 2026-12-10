using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Management;
using System.Runtime.InteropServices;

namespace KatanaPowerToggle
{
    public class ProcInfo
    {
        public int Pid { get; set; }
        public int ParentPid { get; set; }
        public string Name { get; set; }
        public string BaseName { get; set; }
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

        public CleanupResult()
        {
            ClosedNames = new List<string>();
        }
    }

    public class RelaunchResult
    {
        public int LaunchedCount { get; set; }
        public List<string> LaunchedNames { get; set; }
        public List<string> SkippedNames { get; set; }

        public RelaunchResult()
        {
            LaunchedNames = new List<string>();
            SkippedNames = new List<string>();
        }
    }

    public static class ProcessManager
    {
        private const uint PROCESS_QUERY_INFORMATION = 0x0400;
        private const uint TOKEN_DUPLICATE = 0x0002;
        private const uint TOKEN_QUERY = 0x0008;
        private const uint TOKEN_ASSIGN_PRIMARY = 0x0001;
        private const uint MAXIMUM_ALLOWED = 0x02000000;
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

        [DllImport("user32.dll")]
        private static extern IntPtr GetShellWindow();

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out int lpdwProcessId);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, int dwProcessId);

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

        public static List<ProcInfo> GetProcessSnapshot()
        {
            List<ProcInfo> list = new List<ProcInfo>();
            try
            {
                using (ManagementObjectSearcher searcher = new ManagementObjectSearcher(
                    "SELECT ProcessId, ParentProcessId, Name, CommandLine FROM Win32_Process"))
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

        public static CleanupResult CleanBackgroundApps(AppConfig cfg)
        {
            CleanupPlan plan = PlanBatteryCleanup(cfg);
            CleanupResult result = new CleanupResult();
            HashSet<string> uniqueNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < plan.TargetsToKill.Count; i++)
            {
                ProcInfo target = plan.TargetsToKill[i];
                try
                {
                    using (Process proc = Process.GetProcessById(target.Pid))
                    {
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

            return result;
        }

        public static RelaunchResult RelaunchAppsUnelevated(AppConfig cfg)
        {
            RelaunchResult result = new RelaunchResult();
            if (cfg.AppsToRelaunchOnAc == null || cfg.AppsToRelaunchOnAc.Count == 0)
            {
                return result;
            }

            List<ProcInfo> allProcs = GetProcessSnapshot();

            for (int i = 0; i < cfg.AppsToRelaunchOnAc.Count; i++)
            {
                RelaunchAppEntry entry = cfg.AppsToRelaunchOnAc[i];
                if (entry == null || string.IsNullOrEmpty(entry.Executable)) continue;

                if (IsEntryRunning(entry, allProcs))
                {
                    result.SkippedNames.Add(entry.Name);
                    continue;
                }

                if (!File.Exists(entry.Executable))
                {
                    result.SkippedNames.Add(entry.Name);
                    continue;
                }

                bool launched = StartUnelevated(entry.Executable, entry.Arguments);
                if (launched)
                {
                    result.LaunchedCount++;
                    result.LaunchedNames.Add(entry.Name);
                }
                else
                {
                    result.SkippedNames.Add(entry.Name);
                }
            }

            return result;
        }

        private static bool IsEntryRunning(RelaunchAppEntry entry, List<ProcInfo> allProcs)
        {
            string targetProc = NormalizeName(entry.CheckProcessName);
            for (int i = 0; i < allProcs.Count; i++)
            {
                ProcInfo p = allProcs[i];
                if (!string.IsNullOrEmpty(targetProc) &&
                    !string.Equals(p.BaseName, targetProc, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (!string.IsNullOrEmpty(entry.CheckCommandLineContains))
                {
                    if (!string.IsNullOrEmpty(p.CommandLine) &&
                        p.CommandLine.IndexOf(entry.CheckCommandLineContains, StringComparison.OrdinalIgnoreCase) >= 0)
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

        private static bool StartUnelevated(string executablePath, string arguments)
        {
            IntPtr hShellProcess = IntPtr.Zero;
            IntPtr hShellToken = IntPtr.Zero;
            IntPtr hPrimaryToken = IntPtr.Zero;

            try
            {
                IntPtr shellHwnd = GetShellWindow();
                if (shellHwnd != IntPtr.Zero)
                {
                    int shellPid = 0;
                    GetWindowThreadProcessId(shellHwnd, out shellPid);
                    if (shellPid > 0)
                    {
                        hShellProcess = OpenProcess(PROCESS_QUERY_INFORMATION, false, shellPid);
                        if (hShellProcess != IntPtr.Zero &&
                            OpenProcessToken(hShellProcess, TOKEN_DUPLICATE | TOKEN_QUERY, out hShellToken))
                        {
                            if (DuplicateTokenEx(
                                hShellToken,
                                TOKEN_QUERY | TOKEN_DUPLICATE | TOKEN_ASSIGN_PRIMARY | MAXIMUM_ALLOWED,
                                IntPtr.Zero,
                                SecurityImpersonation,
                                TokenPrimary,
                                out hPrimaryToken))
                            {
                                string cmdLine = string.IsNullOrEmpty(arguments)
                                    ? string.Format("\"{0}\"", executablePath)
                                    : string.Format("\"{0}\" {1}", executablePath, arguments);

                                string workDir = Path.GetDirectoryName(executablePath);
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
                        }
                    }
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

            try
            {
                if (string.IsNullOrEmpty(arguments))
                {
                    Process.Start("explorer.exe", string.Format("\"{0}\"", executablePath));
                    return true;
                }
                ProcessStartInfo fallback = new ProcessStartInfo();
                fallback.FileName = executablePath;
                fallback.Arguments = arguments;
                fallback.WorkingDirectory = Path.GetDirectoryName(executablePath);
                fallback.UseShellExecute = true;
                Process.Start(fallback);
                return true;
            }
            catch
            {
                return false;
            }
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
