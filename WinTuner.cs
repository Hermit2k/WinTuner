using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace WinTuner
{
    internal static class I18n
    {
        public static bool En { get; set; }
        public static string T(string vi, string en) { return En ? en : vi; }

        public static void Init()
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(@"Software\WinTunerApp"))
                {
                    if (k != null)
                    {
                        string saved = k.GetValue("Lang") as string;
                        if (string.Equals(saved, "en", StringComparison.OrdinalIgnoreCase)) { En = true; return; }
                        if (string.Equals(saved, "vi", StringComparison.OrdinalIgnoreCase)) { En = false; return; }
                    }
                }
            }
            catch { }
            En = !string.Equals(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName, "vi", StringComparison.OrdinalIgnoreCase);
        }

        public static void Toggle()
        {
            En = !En;
            try
            {
                using (var k = Registry.CurrentUser.CreateSubKey(@"Software\WinTunerApp"))
                {
                    if (k != null) k.SetValue("Lang", En ? "en" : "vi");
                }
            }
            catch { }
        }
    }

    internal enum GpuSupportState
    {
        Ready,
        NoNvidiaGpu,
        AfterburnerMissing,
        MissingDefaultsCurve
    }

    internal static class HardwareInfo
    {
        public static string CpuName { get; private set; }
        public static double CpuBaseMhz { get; private set; }
        public static string GpuName { get; private set; }
        public static bool HasNvidiaGpu { get; private set; }
        public static bool IsWindows11 { get; private set; }
        public static string AfterburnerDir { get; private set; }
        public static string AfterburnerExe { get; private set; }
        public static string AfterburnerProfilesDir { get; private set; }

        public static void Detect(bool simulateNoAfterburner = false)
        {
            DetectOs();
            DetectCpu();
            DetectGpu();
            if (simulateNoAfterburner)
            {
                AfterburnerDir = null;
                AfterburnerExe = null;
                AfterburnerProfilesDir = null;
            }
            else
            {
                DetectAfterburner();
            }
        }

        private static void DetectOs()
        {
            IsWindows11 = false;
            try
            {
                using (var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
                {
                    if (k != null)
                    {
                        string bStr = k.GetValue("CurrentBuildNumber") as string;
                        int build;
                        if (int.TryParse(bStr, out build) && build >= 22000)
                            IsWindows11 = true;
                    }
                }
            }
            catch { }
        }

        private static void DetectCpu()
        {
            CpuName = "Unknown CPU";
            CpuBaseMhz = 2500;
            try
            {
                using (var k = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0"))
                {
                    if (k != null)
                    {
                        string raw = k.GetValue("ProcessorNameString") as string;
                        if (!string.IsNullOrEmpty(raw))
                        {
                            string s = raw
                                .Replace("(R)", "")
                                .Replace("(TM)", "")
                                .Replace("CPU", "")
                                .Replace("Processor", "")
                                .Replace("with Radeon Graphics", "")
                                .Trim();
                            int atIdx = s.IndexOf('@');
                            if (atIdx > 0) s = s.Substring(0, atIdx).Trim();
                            s = Regex.Replace(s, @"\s{2,}", " ");
                            if (s.Length > 28) s = s.Substring(0, 28).Trim();
                            CpuName = s;
                        }
                        object m = k.GetValue("~MHz");
                        if (m != null)
                        {
                            double val = Convert.ToDouble(m);
                            if (val >= 800 && val <= 7000) CpuBaseMhz = val;
                        }
                    }
                }
            }
            catch { }
        }

        private static void DetectGpu()
        {
            GpuName = "Integrated / Standard GPU";
            HasNvidiaGpu = false;
            string nvidiaName = null;
            string amdName = null;
            string intelName = null;

            try
            {
                using (var cls = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}"))
                {
                    if (cls != null)
                    {
                        foreach (string sub in cls.GetSubKeyNames())
                        {
                            if (sub.Length != 4) continue;
                            try
                            {
                                using (var sk = cls.OpenSubKey(sub))
                                {
                                    if (sk == null) continue;
                                    string desc = sk.GetValue("DriverDesc") as string;
                                    string prov = (sk.GetValue("ProviderName") as string) ?? "";
                                    if (string.IsNullOrEmpty(desc)) continue;
                                    string low = desc.ToLowerInvariant();
                                    string provLow = prov.ToLowerInvariant();
                                    if (provLow.Contains("nvidia") || low.Contains("nvidia") || low.Contains("geforce") || low.Contains("quadro") || low.Contains("rtx ") || low.Contains("gtx "))
                                    {
                                        nvidiaName = desc;
                                    }
                                    else if (provLow.Contains("amd") || low.Contains("amd") || low.Contains("radeon"))
                                    {
                                        if (amdName == null) amdName = desc;
                                    }
                                    else if (provLow.Contains("intel") || low.Contains("intel"))
                                    {
                                        if (intelName == null) intelName = desc;
                                    }
                                }
                            }
                            catch { }
                        }
                    }
                }
            }
            catch { }

            // Fallback: query nvidia-smi in case Registry class key is non-standard
            if (string.IsNullOrEmpty(nvidiaName))
            {
                try
                {
                    var psi = new ProcessStartInfo
                    {
                        FileName = "nvidia-smi",
                        Arguments = "--query-gpu=name --format=csv,noheader",
                        RedirectStandardOutput = true,
                        UseShellExecute = false,
                        CreateNoWindow = true
                    };
                    using (var p = Process.Start(psi))
                    {
                        string o = p.StandardOutput.ReadToEnd().Trim();
                        p.WaitForExit(3000);
                        if (!string.IsNullOrEmpty(o) && !o.ToLowerInvariant().Contains("failed"))
                        {
                            string firstLine = o.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)[0].Trim();
                            if (!string.IsNullOrEmpty(firstLine)) nvidiaName = firstLine;
                        }
                    }
                }
                catch { }
            }

            if (!string.IsNullOrEmpty(nvidiaName))
            {
                HasNvidiaGpu = true;
                GpuName = ShortenGpuName(nvidiaName);
            }
            else if (!string.IsNullOrEmpty(amdName))
            {
                GpuName = ShortenGpuName(amdName);
            }
            else if (!string.IsNullOrEmpty(intelName))
            {
                GpuName = ShortenGpuName(intelName);
            }
        }

        private static string ShortenGpuName(string raw)
        {
            string s = raw
                .Replace("NVIDIA GeForce ", "")
                .Replace("NVIDIA ", "")
                .Replace("Laptop GPU", "Laptop")
                .Replace("(R)", "")
                .Replace("(TM)", "")
                .Trim();
            s = Regex.Replace(s, @"\s{2,}", " ");
            if (s.Length > 26) s = s.Substring(0, 26).Trim();
            return s;
        }

        private static bool TrySetAfterburnerFromPath(string pathOrExe)
        {
            if (string.IsNullOrEmpty(pathOrExe)) return false;
            try
            {
                string clean = pathOrExe.Trim();
                // Strip leading quote and trailing arguments/icon index
                if (clean.StartsWith("\""))
                {
                    int q2 = clean.IndexOf('"', 1);
                    if (q2 > 1) clean = clean.Substring(1, q2 - 1);
                    else clean = clean.Trim('"');
                }
                else
                {
                    int comma = clean.IndexOf(',');
                    if (comma > 0) clean = clean.Substring(0, comma).Trim();
                    int exeIdx = clean.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
                    if (exeIdx > 0) clean = clean.Substring(0, exeIdx + 4).Trim();
                }

                string dir = clean;
                if (clean.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                    dir = Path.GetDirectoryName(clean);
                if (string.IsNullOrEmpty(dir)) return false;

                string exe = Path.Combine(dir, "MSIAfterburner.exe");
                if (File.Exists(exe))
                {
                    AfterburnerDir = dir;
                    AfterburnerExe = exe;
                    AfterburnerProfilesDir = Path.Combine(dir, "Profiles");
                    return true;
                }
            }
            catch { }
            return false;
        }

        private static string ResolveShortcutTarget(string lnkPath)
        {
            try
            {
                Type shellType = Type.GetTypeFromProgID("WScript.Shell");
                if (shellType == null) return null;
                object shell = Activator.CreateInstance(shellType);
                object sc = shellType.InvokeMember("CreateShortcut", System.Reflection.BindingFlags.InvokeMethod, null, shell, new object[] { lnkPath });
                if (sc == null) return null;
                return sc.GetType().InvokeMember("TargetPath", System.Reflection.BindingFlags.GetProperty, null, sc, null) as string;
            }
            catch { return null; }
        }

        public static void SaveCustomAfterburnerPath(string exePath)
        {
            try
            {
                using (var k = Registry.CurrentUser.CreateSubKey(@"Software\WinTunerApp"))
                {
                    if (k != null) k.SetValue("CustomAfterburnerPath", exePath ?? "");
                }
            }
            catch { }
        }

        private static void DetectAfterburner()
        {
            AfterburnerDir = null;
            AfterburnerExe = null;
            AfterburnerProfilesDir = null;

            // 1. User-selected custom path saved in Registry
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(@"Software\WinTunerApp"))
                {
                    if (k != null)
                    {
                        string saved = k.GetValue("CustomAfterburnerPath") as string;
                        if (TrySetAfterburnerFromPath(saved)) return;
                    }
                }
            }
            catch { }

            // 2. Currently running MSIAfterburner.exe process (catches portable / any drive instantly)
            try
            {
                var procs = Process.GetProcessesByName("MSIAfterburner");
                foreach (var p in procs)
                {
                    try
                    {
                        string fn = p.MainModule != null ? p.MainModule.FileName : null;
                        if (TrySetAfterburnerFromPath(fn)) return;
                    }
                    catch { }
                    finally { p.Dispose(); }
                }
            }
            catch { }

            // 3. Registry 32-bit & 64-bit views (HKLM + HKCU): direct keys + full Uninstall scan + App Paths
            var regTargets = new[]
            {
                new { Hive = RegistryHive.LocalMachine, View = RegistryView.Registry32 },
                new { Hive = RegistryHive.LocalMachine, View = RegistryView.Registry64 },
                new { Hive = RegistryHive.CurrentUser,  View = RegistryView.Default }
            };

            string[] directSubkeys = new[]
            {
                @"SOFTWARE\MSI\Afterburner",
                @"SOFTWARE\Unwinder\Afterburner",
                @"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\MSIAfterburner.exe"
            };

            foreach (var rt in regTargets)
            {
                try
                {
                    using (var baseKey = RegistryKey.OpenBaseKey(rt.Hive, rt.View))
                    {
                        foreach (string sub in directSubkeys)
                        {
                            try
                            {
                                using (var k = baseKey.OpenSubKey(sub))
                                {
                                    if (k == null) continue;
                                    if (TrySetAfterburnerFromPath(k.GetValue("InstallPath") as string)) return;
                                    if (TrySetAfterburnerFromPath(k.GetValue("Path") as string)) return;
                                    if (TrySetAfterburnerFromPath(k.GetValue("") as string)) return;
                                }
                            }
                            catch { }
                        }

                        // Scan ALL Uninstall subkeys for any Afterburner version/name
                        try
                        {
                            using (var uninstRoot = baseKey.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"))
                            {
                                if (uninstRoot != null)
                                {
                                    foreach (string skName in uninstRoot.GetSubKeyNames())
                                    {
                                        try
                                        {
                                            using (var sk = uninstRoot.OpenSubKey(skName))
                                            {
                                                if (sk == null) continue;
                                                string dn = (sk.GetValue("DisplayName") as string) ?? "";
                                                if (skName.IndexOf("Afterburner", StringComparison.OrdinalIgnoreCase) < 0 &&
                                                    dn.IndexOf("Afterburner", StringComparison.OrdinalIgnoreCase) < 0)
                                                    continue;
                                                if (TrySetAfterburnerFromPath(sk.GetValue("InstallLocation") as string)) return;
                                                if (TrySetAfterburnerFromPath(sk.GetValue("InstallPath") as string)) return;
                                                if (TrySetAfterburnerFromPath(sk.GetValue("DisplayIcon") as string)) return;
                                                if (TrySetAfterburnerFromPath(sk.GetValue("UninstallString") as string)) return;
                                            }
                                        }
                                        catch { }
                                    }
                                }
                            }
                        }
                        catch { }
                    }
                }
                catch { }
            }

            // 4. Scan Start Menu & Desktop shortcuts (.lnk)
            string[] shortcutRoots = new[]
            {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu), "Programs"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.StartMenu), "Programs"),
                Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory),
                Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)
            };
            foreach (string root in shortcutRoots)
            {
                if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) continue;
                try
                {
                    foreach (string lnk in Directory.GetFiles(root, "*Afterburner*.lnk", SearchOption.AllDirectories))
                    {
                        string target = ResolveShortcutTarget(lnk);
                        if (TrySetAfterburnerFromPath(target)) return;
                    }
                }
                catch { }
            }

            // 5. Scan common folders across ALL fixed drives (C:, D:, E:, F:...) + LocalAppData
            var dirs = new List<string>();
            dirs.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "MSI Afterburner"));
            dirs.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "MSI Afterburner"));
            dirs.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MSI Afterburner"));
            dirs.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "MSI Afterburner"));

            try
            {
                foreach (var drv in DriveInfo.GetDrives())
                {
                    if (!drv.IsReady || drv.DriveType != DriveType.Fixed) continue;
                    string r = drv.RootDirectory.FullName;
                    dirs.Add(Path.Combine(r, @"Program Files (x86)\MSI Afterburner"));
                    dirs.Add(Path.Combine(r, @"Program Files\MSI Afterburner"));
                    dirs.Add(Path.Combine(r, "MSI Afterburner"));
                    dirs.Add(Path.Combine(r, @"Tools\MSI Afterburner"));
                    dirs.Add(Path.Combine(r, @"Apps\MSI Afterburner"));
                    dirs.Add(Path.Combine(r, @"Games\MSI Afterburner"));
                }
            }
            catch { }

            foreach (string d in dirs)
            {
                if (TrySetAfterburnerFromPath(d)) return;
            }
        }
    }

    internal static class NativePower
    {
        public static Guid SUB_PROCESSOR    = new Guid("54533251-82be-4824-96c1-47b60b740d00");
        public static Guid PROCTHROTTLEMAX  = new Guid("bc5038f7-23e0-4960-96da-33abaf5935ec");
        public static Guid PROCTHROTTLEMAX1 = new Guid("bc5038f7-23e0-4960-96da-33abaf5935ed");
        public static Guid PROCTHROTTLEMAX2 = new Guid("bc5038f7-23e0-4960-96da-33abaf5935ee");
        public static Guid PERFBOOSTMODE    = new Guid("be337238-0d82-4146-a960-4f3749d470c7");

        public static readonly Guid OVERLAY_EFFICIENCY  = new Guid("961cc777-2547-4f9d-8174-7d86181b8a7a");
        public static readonly Guid OVERLAY_BALANCED    = Guid.Empty;
        public static readonly Guid OVERLAY_PERFORMANCE = new Guid("ded574b5-45a0-4f42-8737-46345c09c238");

        private static readonly Guid[] ThrottleGuids = new[] { PROCTHROTTLEMAX, PROCTHROTTLEMAX1, PROCTHROTTLEMAX2 };

        [DllImport("powrprof.dll")] private static extern uint PowerGetActiveScheme(IntPtr UserRootPowerKey, out IntPtr ActivePolicyGuid);
        [DllImport("powrprof.dll")] private static extern uint PowerReadACValueIndex(IntPtr RootPowerKey, ref Guid SchemeGuid, ref Guid SubGroupGuid, ref Guid SettingGuid, out uint AcValueIndex);
        [DllImport("powrprof.dll")] private static extern uint PowerReadDCValueIndex(IntPtr RootPowerKey, ref Guid SchemeGuid, ref Guid SubGroupGuid, ref Guid SettingGuid, out uint DcValueIndex);
        [DllImport("powrprof.dll")] private static extern uint PowerWriteACValueIndex(IntPtr RootPowerKey, ref Guid SchemeGuid, ref Guid SubGroupGuid, ref Guid SettingGuid, uint AcValueIndex);
        [DllImport("powrprof.dll")] private static extern uint PowerWriteDCValueIndex(IntPtr RootPowerKey, ref Guid SchemeGuid, ref Guid SubGroupGuid, ref Guid SettingGuid, uint DcValueIndex);
        [DllImport("powrprof.dll")] private static extern uint PowerSetActiveScheme(IntPtr UserRootPowerKey, ref Guid SchemeGuid);
        [DllImport("powrprof.dll")] private static extern uint PowerGetEffectiveOverlayScheme(out Guid EffectiveOverlayGuid);
        [DllImport("powrprof.dll")] private static extern uint PowerSetActiveOverlayScheme(Guid OverlaySchemeGuid);
        [DllImport("kernel32.dll")] private static extern IntPtr LocalFree(IntPtr hMem);
        [DllImport("user32.dll")]   public static extern bool SetProcessDPIAware();
        [DllImport("dwmapi.dll")]   private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        public static void EnableDarkTitleBar(IntPtr hwnd)
        {
            try { int val = 1; DwmSetWindowAttribute(hwnd, 20, ref val, sizeof(int)); } catch { }
        }

        public static bool TryGetActiveScheme(out Guid scheme)
        {
            scheme = Guid.Empty;
            IntPtr ptr = IntPtr.Zero;
            if (PowerGetActiveScheme(IntPtr.Zero, out ptr) != 0 || ptr == IntPtr.Zero) return false;
            try { scheme = (Guid)Marshal.PtrToStructure(ptr, typeof(Guid)); return true; }
            finally { LocalFree(ptr); }
        }

        public static bool ReadValue(Guid setting, out uint ac, out uint dc)
        {
            ac = 0; dc = 0;
            Guid scheme;
            if (!TryGetActiveScheme(out scheme)) return false;
            return PowerReadACValueIndex(IntPtr.Zero, ref scheme, ref SUB_PROCESSOR, ref setting, out ac) == 0
                && PowerReadDCValueIndex(IntPtr.Zero, ref scheme, ref SUB_PROCESSOR, ref setting, out dc) == 0;
        }

        public static bool WriteThrottleMax(uint pct, bool includeDc)
        {
            Guid scheme;
            if (!TryGetActiveScheme(out scheme)) return false;
            bool ok = true;
            for (int i = 0; i < ThrottleGuids.Length; i++)
            {
                Guid g = ThrottleGuids[i];
                if (PowerWriteACValueIndex(IntPtr.Zero, ref scheme, ref SUB_PROCESSOR, ref g, pct) != 0) ok = false;
                if (includeDc && PowerWriteDCValueIndex(IntPtr.Zero, ref scheme, ref SUB_PROCESSOR, ref g, pct) != 0) ok = false;
            }
            if (PowerSetActiveScheme(IntPtr.Zero, ref scheme) != 0) ok = false;
            return ok;
        }

        public static bool WriteBoostMode(uint mode, bool includeDc)
        {
            Guid scheme;
            if (!TryGetActiveScheme(out scheme)) return false;
            bool ok = PowerWriteACValueIndex(IntPtr.Zero, ref scheme, ref SUB_PROCESSOR, ref PERFBOOSTMODE, mode) == 0;
            if (includeDc) ok &= PowerWriteDCValueIndex(IntPtr.Zero, ref scheme, ref SUB_PROCESSOR, ref PERFBOOSTMODE, mode) == 0;
            ok &= PowerSetActiveScheme(IntPtr.Zero, ref scheme) == 0;
            return ok;
        }

        public static Guid GetOverlay()
        {
            try
            {
                Guid g;
                return PowerGetEffectiveOverlayScheme(out g) == 0 ? g : Guid.Empty;
            }
            catch { return Guid.Empty; }
        }

        public static bool SetOverlay(Guid overlay)
        {
            try { return PowerSetActiveOverlayScheme(overlay) == 0; }
            catch { return false; }
        }
    }

    internal static class VfCurveManager
    {
        private const string CurveSentinel = "-502296";
        public const int SafeCommunityOffsetMhz = 120; // Safe universal UV+OC offset for any NVIDIA silicon

        public struct GpuPreset
        {
            public int Slot;
            public string NameVi;
            public string NameEn;
            public string Name { get { return I18n.En ? NameEn : NameVi; } }
            public int TargetMv;
            public int TargetMhz;
            public int MemOffsetMhz;
        }

        public struct VfPoint
        {
            public int Index;
            public float Mv;
            public float BaseMhz;
            public float DeltaMhz;
        }

        private static string cachedCfgPath;
        private static byte[] cachedDefaultBytes;
        private static List<VfPoint> cachedDefaultPoints;
        public static GpuPreset[] AutoPresets { get; private set; }
        public static GpuSupportState State { get; private set; }
        public static string StateMessage { get; private set; }

        public static void Reload()
        {
            cachedCfgPath = null;
            cachedDefaultBytes = null;
            cachedDefaultPoints = null;
            AutoPresets = new GpuPreset[0];

            if (!HardwareInfo.HasNvidiaGpu)
            {
                State = GpuSupportState.NoNvidiaGpu;
                StateMessage = "Không phát hiện GPU NVIDIA — mục Undervolt GPU tự động ẩn.";
                return;
            }

            if (string.IsNullOrEmpty(HardwareInfo.AfterburnerExe) || !File.Exists(HardwareInfo.AfterburnerExe))
            {
                State = GpuSupportState.AfterburnerMissing;
                StateMessage = "Chưa cài đặt MSI Afterburner.";
                return;
            }

            string err;
            if (!LoadDefaults(out err))
            {
                State = GpuSupportState.MissingDefaultsCurve;
                StateMessage = err;
                return;
            }

            BuildAutoPresetsFromCardCurve();
            State = GpuSupportState.Ready;
            StateMessage = "Sẵn sàng (" + cachedDefaultPoints.Count + " điểm VF).";
        }

        private static List<string> FindAllCandidateNvidiaCfgs()
        {
            var results = new List<string>();
            var searchDirs = new List<string>();
            string pDir = HardwareInfo.AfterburnerProfilesDir;
            if (!string.IsNullOrEmpty(pDir) && Directory.Exists(pDir))
                searchDirs.Add(pDir);

            // Also check Windows UAC VirtualStore in case Afterburner wrote there without elevation
            try
            {
                if (!string.IsNullOrEmpty(pDir) && pDir.Length > 3 && pDir[1] == ':')
                {
                    string rel = pDir.Substring(3);
                    string vs = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"VirtualStore\" + rel);
                    if (Directory.Exists(vs)) searchDirs.Add(vs);
                }
            }
            catch { }

            foreach (string d in searchDirs)
            {
                try
                {
                    foreach (string f in Directory.GetFiles(d, "VEN_10DE*.cfg"))
                    {
                        if (f.EndsWith(".bak", StringComparison.OrdinalIgnoreCase)) continue;
                        results.Add(f);
                    }
                }
                catch { }
            }
            return results;
        }

        private static string ExtractBestVfCurveHex(string content)
        {
            if (string.IsNullOrEmpty(content)) return null;

            // 1. Prefer [Defaults] section strictly (stop at next section header)
            var defSec = Regex.Match(content, @"(?m)^\[Defaults\][^\r\n]*\r?\n((?:(?!\[)[^\r\n]*\r?\n?)*)");
            if (defSec.Success)
            {
                var mDef = Regex.Match(defSec.Groups[1].Value, @"VFCurve=([0-9A-Fa-f]{48,})");
                if (mDef.Success) return mDef.Groups[1].Value.Trim();
            }

            // 2. Fallback: any valid VFCurve in [Profile1..5] or [Startup]
            var mAny = Regex.Match(content, @"VFCurve=([0-9A-Fa-f]{48,})");
            if (mAny.Success) return mAny.Groups[1].Value.Trim();

            return null;
        }

        public static string FindNvidiaProfileCfg()
        {
            if (!string.IsNullOrEmpty(cachedCfgPath) && File.Exists(cachedCfgPath))
                return cachedCfgPath;

            var files = FindAllCandidateNvidiaCfgs();
            string bestWithCurve = null;
            long bestCurveLen = -1;
            string bestAny = null;
            long bestAnyLen = -1;

            foreach (string f in files)
            {
                try
                {
                    long len = new FileInfo(f).Length;
                    if (len > bestAnyLen) { bestAnyLen = len; bestAny = f; }
                    string txt = File.ReadAllText(f);
                    if (!string.IsNullOrEmpty(ExtractBestVfCurveHex(txt)) && len > bestCurveLen)
                    {
                        bestCurveLen = len;
                        bestWithCurve = f;
                    }
                }
                catch { }
            }

            cachedCfgPath = bestWithCurve ?? bestAny;
            return cachedCfgPath;
        }

        private static byte[] HexToBytes(string hex)
        {
            int n = hex.Length / 2;
            byte[] data = new byte[n];
            for (int i = 0; i < n; i++)
                data[i] = byte.Parse(hex.Substring(i * 2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            return data;
        }

        private static string BytesToHex(byte[] data)
        {
            var sb = new StringBuilder(data.Length * 2);
            for (int i = 0; i < data.Length; i++)
                sb.Append(data[i].ToString("X2"));
            return sb.ToString();
        }

        private static bool LoadDefaults(out string error)
        {
            error = null;
            string cfgPath = FindNvidiaProfileCfg();
            if (string.IsNullOrEmpty(cfgPath))
            {
                error = "Chưa có file VEN_10DE*.cfg trong MSI Afterburner\\Profiles.";
                return false;
            }

            try
            {
                string content = File.ReadAllText(cfgPath);
                string hex = ExtractBestVfCurveHex(content);
                if (string.IsNullOrEmpty(hex))
                {
                    error = "File " + Path.GetFileName(cfgPath) + " chưa có dữ liệu VFCurve (cần mở Ctrl+F → Apply → Lưu ô 1).";
                    return false;
                }
                byte[] raw = HexToBytes(hex);
                if (raw.Length < 24)
                {
                    error = "Dữ liệu VFCurve không hợp lệ.";
                    return false;
                }
                uint count = BitConverter.ToUInt32(raw, 4);
                byte[] zeroBytes = BitConverter.GetBytes(0f);
                var pts = new List<VfPoint>();
                for (int i = 0; i < count; i++)
                {
                    int off = 12 + i * 12;
                    if (off + 12 > raw.Length) break;
                    float mv  = BitConverter.ToSingle(raw, off);
                    float mhz = BitConverter.ToSingle(raw, off + 4);
                    // Zero out delta in cached base template so fallback from [Profile1..5] is pure stock
                    Buffer.BlockCopy(zeroBytes, 0, raw, off + 8, 4);
                    if (mv > 100f && mhz > 50f)
                        pts.Add(new VfPoint { Index = i, Mv = mv, BaseMhz = mhz, DeltaMhz = 0f });
                }
                if (pts.Count < 15)
                {
                    error = "Bảng VF gốc chưa đầy đủ (" + pts.Count + " điểm).";
                    return false;
                }
                cachedDefaultBytes = raw;
                cachedDefaultPoints = pts;
                return true;
            }
            catch (Exception ex)
            {
                error = "Lỗi đọc VFCurve: " + ex.Message;
                return false;
            }
        }

        // Automatically derives 5 well-balanced presets tailored to THIS specific GPU's real VF curve
        private static void BuildAutoPresetsFromCardCurve()
        {
            float maxClk = 0f;
            foreach (var p in cachedDefaultPoints)
                if (p.BaseMhz > maxClk) maxClk = p.BaseMhz;

            float vLo = 800f;
            foreach (var p in cachedDefaultPoints)
            {
                if (p.Mv >= 750f && p.BaseMhz >= maxClk * 0.62f)
                {
                    vLo = p.Mv;
                    break;
                }
            }
            vLo = Math.Max(750f, Math.Min(825f, vLo));

            float vHi = 925f;
            foreach (var p in cachedDefaultPoints)
            {
                if (p.Mv >= vLo + 75f && p.BaseMhz >= maxClk * 0.80f)
                {
                    vHi = p.Mv;
                    break;
                }
            }
            vHi = Math.Max(vLo + 80f, Math.Min(1000f, vHi));

            float[] ratios = new[] { 0.00f, 0.22f, 0.44f, 0.66f, 1.00f };
            string[] namesVi = new[]
            {
                "P1 · Cực mát",
                "P2 · Siêu mát",
                "P3 · Cân bằng ★",
                "P4 · Mạnh mát",
                "P5 · Hiệu năng"
            };
            string[] namesEn = new[]
            {
                "P1 · Ultra Cool",
                "P2 · Super Cool",
                "P3 · Balanced ★",
                "P4 · Cool Perf",
                "P5 · High Perf"
            };

            var presets = new GpuPreset[5];
            int prevIdx = -1;
            for (int i = 0; i < 5; i++)
            {
                float targetV = vLo + (vHi - vLo) * ratios[i];
                VfPoint pt = FindClosestPoint(targetV);
                // Ensure strictly ascending distinct hardware voltage points
                if (pt.Index <= prevIdx && prevIdx + 1 < cachedDefaultPoints.Count)
                    pt = cachedDefaultPoints[prevIdx + 1];
                prevIdx = pt.Index;

                presets[i] = new GpuPreset
                {
                    Slot = i + 1,
                    NameVi = namesVi[i],
                    NameEn = namesEn[i],
                    TargetMv = (int)Math.Round(pt.Mv),
                    TargetMhz = (int)Math.Round(pt.BaseMhz) + SafeCommunityOffsetMhz,
                    MemOffsetMhz = 0
                };
            }
            AutoPresets = presets;
        }

        public static List<VfPoint> GetSelectableVoltagePoints()
        {
            var list = new List<VfPoint>();
            if (cachedDefaultPoints == null) return list;
            foreach (var p in cachedDefaultPoints)
            {
                if (p.Mv >= 700f && p.Mv <= 1100f && p.BaseMhz >= 600f)
                    list.Add(p);
            }
            return list;
        }

        public static VfPoint FindClosestPoint(float targetMv)
        {
            if (cachedDefaultPoints == null || cachedDefaultPoints.Count == 0)
                return new VfPoint { Index = 0, Mv = targetMv, BaseMhz = 2000f };

            VfPoint best = cachedDefaultPoints[0];
            float bestDiff = Math.Abs(best.Mv - targetMv);
            for (int i = 1; i < cachedDefaultPoints.Count; i++)
            {
                float d = Math.Abs(cachedDefaultPoints[i].Mv - targetMv);
                if (d < bestDiff) { bestDiff = d; best = cachedDefaultPoints[i]; }
            }
            return best;
        }

        public static string BuildVfCurveHex(int targetMv, int targetMhz, out int actualMv, out int stockMhz, out int offsetMhz)
        {
            actualMv = targetMv;
            stockMhz = targetMhz;
            offsetMhz = 0;
            if (cachedDefaultBytes == null || cachedDefaultPoints == null)
                throw new InvalidOperationException("Chưa tải được bảng VFCurve gốc.");

            byte[] buf = new byte[cachedDefaultBytes.Length];
            Buffer.BlockCopy(cachedDefaultBytes, 0, buf, 0, buf.Length);

            VfPoint anchor = FindClosestPoint(targetMv);
            actualMv = (int)Math.Round(anchor.Mv);
            stockMhz = (int)Math.Round(anchor.BaseMhz);
            float baseOffset = targetMhz - anchor.BaseMhz;
            offsetMhz = (int)Math.Round(baseOffset);

            for (int i = 0; i < cachedDefaultPoints.Count; i++)
            {
                VfPoint pt = cachedDefaultPoints[i];
                int off = 12 + pt.Index * 12;
                if (off + 12 > buf.Length) continue;
                float delta;
                if (pt.Mv <= anchor.Mv + 0.1f)
                {
                    delta = baseOffset;
                    if (pt.BaseMhz + delta < 180f)
                        delta = 180f - pt.BaseMhz;
                }
                else
                {
                    delta = targetMhz - pt.BaseMhz;
                }
                byte[] dBytes = BitConverter.GetBytes(delta);
                Buffer.BlockCopy(dBytes, 0, buf, off + 8, 4);
            }
            return BytesToHex(buf);
        }

        private static string FormatProfileSection(int slot, string vfHex, int memOffsetMhz)
        {
            long memKhz = (long)memOffsetMhz * 1000L;
            return string.Format(
                "[Profile{0}]\r\nFormat=2\r\nCoreClkBoost={1}\r\nVFCurve={2}\r\nMemClkBoost={3}\r\n",
                slot, CurveSentinel, vfHex, memKhz);
        }

        private static string ReplaceOrAppendSection(string content, string sectionName, string replacementBlock)
        {
            string pattern = @"(?m)^\[" + Regex.Escape(sectionName) + @"\][^\r\n]*\r?\n(?:(?!\[)[^\r\n]*\r?\n?)*";
            if (Regex.IsMatch(content, pattern))
                return Regex.Replace(content, pattern, m => replacementBlock, RegexOptions.None);

            int defIdx = content.IndexOf("[Defaults]", StringComparison.OrdinalIgnoreCase);
            if (defIdx >= 0)
                return content.Substring(0, defIdx) + replacementBlock + content.Substring(defIdx);

            if (!content.EndsWith("\n")) content += "\r\n";
            return content + replacementBlock;
        }

        private static void EnsureProfileSlotFiles()
        {
            string pDir = HardwareInfo.AfterburnerProfilesDir;
            if (string.IsNullOrEmpty(pDir)) return;
            for (int i = 1; i <= 5; i++)
            {
                string pf = Path.Combine(pDir, string.Format("Profile{0}.cfg", i));
                if (!File.Exists(pf))
                {
                    try { File.WriteAllText(pf, "[Settings]\r\nProfileContents=1\r\n"); } catch { }
                }
            }
        }

        private static void EnsureBackup(string cfgPath)
        {
            string bak = cfgPath + ".wintuner_orig.bak";
            if (!File.Exists(bak))
            {
                try { File.Copy(cfgPath, bak, false); } catch { }
            }
        }

        public static void StopAfterburnerAndWait()
        {
            var procs = Process.GetProcessesByName("MSIAfterburner");
            foreach (var p in procs)
            {
                try
                {
                    if (p.MainWindowHandle != IntPtr.Zero) p.CloseMainWindow();
                    if (!p.WaitForExit(1200)) p.Kill();
                    p.WaitForExit(1500);
                }
                catch { }
                finally { p.Dispose(); }
            }
            if (procs.Length > 0) Thread.Sleep(250);
        }

        public static bool WriteAllFiveAutoProfiles(out string error)
        {
            error = null;
            if (State != GpuSupportState.Ready || AutoPresets == null || AutoPresets.Length < 5)
            {
                error = StateMessage ?? "GPU chưa sẵn sàng.";
                return false;
            }
            string cfgPath = FindNvidiaProfileCfg();
            if (string.IsNullOrEmpty(cfgPath)) { error = "Không tìm thấy file profile GPU."; return false; }

            try
            {
                StopAfterburnerAndWait();
                EnsureBackup(cfgPath);
                EnsureProfileSlotFiles();

                string content = File.ReadAllText(cfgPath);
                for (int i = 0; i < AutoPresets.Length; i++)
                {
                    var pr = AutoPresets[i];
                    int aMv, sMhz, oMhz;
                    string hex = BuildVfCurveHex(pr.TargetMv, pr.TargetMhz, out aMv, out sMhz, out oMhz);
                    string block = FormatProfileSection(pr.Slot, hex, pr.MemOffsetMhz);
                    content = ReplaceOrAppendSection(content, "Profile" + pr.Slot, block);
                }
                File.WriteAllText(cfgPath, content, Encoding.ASCII);
                return true;
            }
            catch (Exception ex)
            {
                error = "Lỗi ghi 5 Profile tự động: " + ex.Message;
                return false;
            }
        }

        public static bool WriteCustomToSlot5(int targetMv, int targetMhz, int memOffsetMhz, out int actualMv, out int stockMhz, out int offsetMhz, out string error)
        {
            actualMv = targetMv;
            stockMhz = targetMhz;
            offsetMhz = 0;
            error = null;
            if (State != GpuSupportState.Ready)
            {
                error = StateMessage ?? "GPU chưa sẵn sàng.";
                return false;
            }
            string cfgPath = FindNvidiaProfileCfg();
            if (string.IsNullOrEmpty(cfgPath)) { error = "Không tìm thấy file profile GPU."; return false; }

            try
            {
                StopAfterburnerAndWait();
                EnsureBackup(cfgPath);
                EnsureProfileSlotFiles();

                string content = File.ReadAllText(cfgPath);
                string hex = BuildVfCurveHex(targetMv, targetMhz, out actualMv, out stockMhz, out offsetMhz);
                string block = FormatProfileSection(5, hex, memOffsetMhz);
                content = ReplaceOrAppendSection(content, "Profile5", block);
                File.WriteAllText(cfgPath, content, Encoding.ASCII);
                return true;
            }
            catch (Exception ex)
            {
                error = "Lỗi ghi cấu hình chỉnh tay: " + ex.Message;
                return false;
            }
        }
    }

    internal static class DnsHelper
    {
        public struct DnsPreset
        {
            public string LabelVi;
            public string LabelEn;
            public string Label { get { return I18n.En ? LabelEn : LabelVi; } }
            public string ShortName;
            public string V4Primary;
            public string V4Secondary;
            public string V6Primary;
            public string V6Secondary;
            public string DohTemplate;
        }

        public static readonly DnsPreset[] Presets = new[]
        {
            new DnsPreset {
                LabelVi = "AdGuard · 94.140.14.140 (Steam ★)", LabelEn = "AdGuard · 94.140.14.140 (Unfiltered ★)", ShortName = "AdGuard",
                V4Primary = "94.140.14.140", V4Secondary = "94.140.14.141",
                V6Primary = "2a10:50c0::1:ff", V6Secondary = "2a10:50c0::2:ff",
                DohTemplate = "https://unfiltered.adguard-dns.com/dns-query"
            },
            new DnsPreset {
                LabelVi = "AdGuard Chặn QC · 94.140.14.14", LabelEn = "AdGuard AdBlock · 94.140.14.14", ShortName = "AdGuard Ads",
                V4Primary = "94.140.14.14", V4Secondary = "94.140.15.15",
                V6Primary = "2a10:50c0::ad1:ff", V6Secondary = "2a10:50c0::ad2:ff",
                DohTemplate = "https://dns.adguard-dns.com/dns-query"
            },
            new DnsPreset {
                LabelVi = "Cloudflare · 1.1.1.1", LabelEn = "Cloudflare · 1.1.1.1", ShortName = "Cloudflare",
                V4Primary = "1.1.1.1", V4Secondary = "1.0.0.1",
                V6Primary = "2606:4700:4700::1111", V6Secondary = "2606:4700:4700::1001",
                DohTemplate = "https://cloudflare-dns.com/dns-query"
            },
            new DnsPreset {
                LabelVi = "Google · 8.8.8.8", LabelEn = "Google · 8.8.8.8", ShortName = "Google",
                V4Primary = "8.8.8.8", V4Secondary = "8.8.4.4",
                V6Primary = "2001:4860:4860::8888", V6Secondary = "2001:4860:4860::8844",
                DohTemplate = "https://dns.google/dns-query"
            },
            new DnsPreset {
                LabelVi = "OpenDNS · 208.67.222.222", LabelEn = "OpenDNS · 208.67.222.222", ShortName = "OpenDNS",
                V4Primary = "208.67.222.222", V4Secondary = "208.67.220.220",
                V6Primary = "2620:119:35::35", V6Secondary = "2620:119:53::53",
                DohTemplate = "https://doh.opendns.com/dns-query"
            }
        };

        private static readonly string[] SkipKeywords = new[]
        {
            "virtual", "hyper-v", "vethernet", "vmware", "virtualbox",
            "bluetooth", "loopback", "tap-", "wintun", "wireguard",
            "tailscale", "zerotier", "nordlynx", "cloudflare", "warp",
            "wan miniport", "km-test", "teredo", "isatap", "npcap", "radmin", "hamachi"
        };

        public class AdapterDnsSummary
        {
            public List<string> ActiveNames = new List<string>();
            public int MatchedPresetIndex = -1;
            public bool IsCustomDnsActive;
            public string BadgeText = "● Chưa có mạng";
        }

        public static bool IsTargetAdapter(NetworkInterface nic)
        {
            if (nic == null) return false;
            var t = nic.NetworkInterfaceType;
            if (t != NetworkInterfaceType.Wireless80211 &&
                t != NetworkInterfaceType.Ethernet &&
                t != NetworkInterfaceType.GigabitEthernet &&
                t != NetworkInterfaceType.FastEthernetT &&
                t != NetworkInterfaceType.FastEthernetFx)
                return false;

            string name = (nic.Name ?? "").ToLowerInvariant();
            string desc = (nic.Description ?? "").ToLowerInvariant();
            for (int i = 0; i < SkipKeywords.Length; i++)
            {
                if (name.Contains(SkipKeywords[i]) || desc.Contains(SkipKeywords[i]))
                    return false;
            }
            return true;
        }

        private static string ShortLabel(NetworkInterface nic)
        {
            string desc = (nic.Description ?? "").ToLowerInvariant();
            if (desc.Contains("ndis") || desc.Contains("apple mobile") || desc.Contains("usb"))
                return nic.Name + " (USB)";
            return nic.Name;
        }

        private static int MatchPresetByIp(string ip)
        {
            for (int i = 0; i < Presets.Length; i++)
            {
                if (string.Equals(ip, Presets[i].V4Primary, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(ip, Presets[i].V4Secondary, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(ip, Presets[i].V6Primary, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(ip, Presets[i].V6Secondary, StringComparison.OrdinalIgnoreCase))
                    return i;
            }
            return -1;
        }

        public static AdapterDnsSummary Inspect()
        {
            var sum = new AdapterDnsSummary();
            try
            {
                var nics = NetworkInterface.GetAllNetworkInterfaces();
                int activeTotal = 0;
                int matchedIdx = -1;

                foreach (var nic in nics)
                {
                    if (!IsTargetAdapter(nic)) continue;
                    if (nic.OperationalStatus != OperationalStatus.Up) continue;
                    activeTotal++;
                    sum.ActiveNames.Add(ShortLabel(nic));

                    try
                    {
                        var dnsList = nic.GetIPProperties().DnsAddresses;
                        foreach (var ip in dnsList)
                        {
                            string s = ip.ToString();
                            int pct = s.IndexOf('%');
                            if (pct > 0) s = s.Substring(0, pct);

                            int idx = MatchPresetByIp(s);
                            if (idx >= 0 && matchedIdx < 0)
                                matchedIdx = idx;
                        }
                    }
                    catch { }
                }

                sum.MatchedPresetIndex = matchedIdx;
                sum.IsCustomDnsActive = (matchedIdx >= 0);

                if (activeTotal == 0)
                {
                    sum.BadgeText = I18n.T("● Chưa kết nối mạng", "● Not connected");
                }
                else
                {
                    string joined = string.Join(" + ", sum.ActiveNames.ToArray());
                    if (joined.Length > 20) joined = activeTotal + I18n.T(" mạng", " NICs");
                    string dohTag = HardwareInfo.IsWindows11 ? " DoH" : "";
                    if (matchedIdx >= 0)
                        sum.BadgeText = "● " + joined + " · " + Presets[matchedIdx].ShortName + dohTag;
                    else
                        sum.BadgeText = "● " + joined + I18n.T(" · Mặc định ISP", " · Default ISP");
                }
            }
            catch
            {
                sum.BadgeText = I18n.T("● Không đọc được mạng", "● Network error");
            }
            return sum;
        }

        private static int RunCmd(string file, string args)
        {
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = file,
                    Arguments = args,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WindowStyle = ProcessWindowStyle.Hidden
                };
                using (var p = Process.Start(psi))
                {
                    p.WaitForExit(5000);
                    return p.ExitCode;
                }
            }
            catch { return -1; }
        }

        public static List<string> ApplyPresetToAll(int presetIndex)
        {
            var pr = Presets[Math.Max(0, Math.Min(Presets.Length - 1, presetIndex))];
            var applied = new List<string>();
            if (HardwareInfo.IsWindows11)
            {
                RunCmd("netsh", "dns add encryption server=" + pr.V4Primary + " dohtemplate=" + pr.DohTemplate + " autoupgrade=yes udpfallback=yes");
                RunCmd("netsh", "dns add encryption server=" + pr.V4Secondary + " dohtemplate=" + pr.DohTemplate + " autoupgrade=yes udpfallback=yes");
                RunCmd("netsh", "dns add encryption server=" + pr.V6Primary + " dohtemplate=" + pr.DohTemplate + " autoupgrade=yes udpfallback=yes");
                RunCmd("netsh", "dns add encryption server=" + pr.V6Secondary + " dohtemplate=" + pr.DohTemplate + " autoupgrade=yes udpfallback=yes");
            }

            var nics = NetworkInterface.GetAllNetworkInterfaces();
            foreach (var nic in nics)
            {
                if (!IsTargetAdapter(nic)) continue;
                string safeName = nic.Name.Replace("\"", "");
                RunCmd("netsh", string.Format("interface ipv4 set dnsservers name=\"{0}\" source=static address={1} register=primary validate=no", safeName, pr.V4Primary));
                RunCmd("netsh", string.Format("interface ipv4 add dnsservers name=\"{0}\" address={1} index=2 validate=no", safeName, pr.V4Secondary));
                RunCmd("netsh", string.Format("interface ipv6 set dnsservers name=\"{0}\" source=static address={1} register=primary validate=no", safeName, pr.V6Primary));
                RunCmd("netsh", string.Format("interface ipv6 add dnsservers name=\"{0}\" address={1} index=2 validate=no", safeName, pr.V6Secondary));
                applied.Add(ShortLabel(nic));
            }
            RunCmd("ipconfig", "/flushdns");
            return applied;
        }

        public static List<string> ResetDnsToAutoAll()
        {
            var reset = new List<string>();
            var nics = NetworkInterface.GetAllNetworkInterfaces();
            foreach (var nic in nics)
            {
                if (!IsTargetAdapter(nic)) continue;
                string safeName = nic.Name.Replace("\"", "");
                RunCmd("netsh", string.Format("interface ipv4 set dnsservers name=\"{0}\" source=dhcp", safeName));
                RunCmd("netsh", string.Format("interface ipv6 set dnsservers name=\"{0}\" source=dhcp", safeName));
                reset.Add(ShortLabel(nic));
            }
            RunCmd("ipconfig", "/flushdns");
            return reset;
        }
    }

    internal static class DrawHelper
    {
        public static GraphicsPath RoundedRect(Rectangle r, int radius)
        {
            var path = new GraphicsPath();
            int d = Math.Max(2, radius * 2);
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }
    }

    internal class RoundedCard : Panel
    {
        public Color FillColor = Color.FromArgb(24, 28, 37);
        public Color BorderColor = Color.FromArgb(42, 49, 64);
        public int Radius = 10;

        public RoundedCard()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new Rectangle(0, 0, Width - 1, Height - 1);
            using (var path = DrawHelper.RoundedRect(r, Radius))
            using (var b = new SolidBrush(FillColor))
            using (var p = new Pen(BorderColor, 1f))
            {
                e.Graphics.FillPath(b, path);
                e.Graphics.DrawPath(p, path);
            }
        }
    }

    internal class SelectTile : Control
    {
        public string Title = "";
        public string Subtitle = "";
        public Color AccentFill   = Color.FromArgb(14, 58, 86);
        public Color AccentBorder = Color.FromArgb(56, 189, 248);
        public Color AccentText   = Color.FromArgb(240, 249, 255);
        public int Radius = 9;
        public float Dpi = 1f;

        private bool _active;
        private bool _hover;
        private bool _pressed;

        public bool IsActive
        {
            get { return _active; }
            set { if (_active != value) { _active = value; Invalidate(); } }
        }

        public SelectTile()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            Cursor = Cursors.Hand;
            BackColor = Color.Transparent;
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; _pressed = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) { _pressed = true; Invalidate(); } base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { _pressed = false; Invalidate(); base.OnMouseUp(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            Color fill = !Enabled ? Color.FromArgb(20, 23, 30)
                       : _active ? AccentFill
                       : _pressed ? Color.FromArgb(42, 48, 62)
                       : _hover ? Color.FromArgb(35, 41, 55)
                       : Color.FromArgb(27, 31, 42);

            Color border = !Enabled ? Color.FromArgb(34, 40, 52)
                         : _active ? AccentBorder
                         : _hover ? Color.FromArgb(72, 84, 108)
                         : Color.FromArgb(46, 54, 70);

            float borderW = (_active && Enabled) ? Math.Max(1.5f, 1.6f * Dpi) : 1f;
            int inset = (_active && Enabled) ? 1 : 0;
            var r = new Rectangle(inset, inset, Width - 1 - inset * 2, Height - 1 - inset * 2);

            using (var path = DrawHelper.RoundedRect(r, Radius))
            using (var b = new SolidBrush(fill))
            using (var p = new Pen(border, borderW))
            {
                g.FillPath(b, path);
                g.DrawPath(p, path);
            }

            int padX = (int)Math.Round(10 * Dpi);
            int padTop = (int)Math.Round(6 * Dpi);
            bool hasSub = !string.IsNullOrEmpty(Subtitle);

            using (var fTitle = new Font("Segoe UI", 9.0f, FontStyle.Bold, GraphicsUnit.Point))
            using (var fSub = new Font("Segoe UI", 7.8f, FontStyle.Regular, GraphicsUnit.Point))
            using (var fCheck = new Font("Segoe UI", 8.8f, FontStyle.Bold, GraphicsUnit.Point))
            {
                Color titleCol = !Enabled ? Color.FromArgb(95, 108, 128)
                               : _active ? AccentText : Color.FromArgb(226, 232, 240);
                Color subCol   = !Enabled ? Color.FromArgb(72, 82, 98)
                               : _active ? Color.FromArgb(203, 213, 225) : Color.FromArgb(138, 152, 174);

                int checkReserve = (_active && Enabled) ? (int)Math.Round(18 * Dpi) : 0;

                if (hasSub)
                {
                    var rTitle = new Rectangle(padX, padTop, Width - padX * 2 - checkReserve, Height / 2);
                    var rSub   = new Rectangle(padX, (int)Math.Round(Height * 0.50), Width - padX * 2, Height / 2 - (int)Math.Round(4 * Dpi));
                    TextRenderer.DrawText(g, Title, fTitle, rTitle, titleCol, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
                    TextRenderer.DrawText(g, Subtitle, fSub, rSub, subCol, TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
                }
                else
                {
                    var rCenter = new Rectangle(padX, 0, Width - padX * 2 - checkReserve, Height);
                    TextRenderer.DrawText(g, Title, fTitle, rCenter, titleCol, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
                }

                if (_active && Enabled)
                {
                    int cw = (int)Math.Round(18 * Dpi);
                    var rChk = new Rectangle(Width - padX - cw + (int)Math.Round(4 * Dpi), hasSub ? padTop : (Height - cw) / 2, cw, cw);
                    TextRenderer.DrawText(g, "✓", fCheck, rChk, AccentBorder, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                }
            }
        }
    }

    internal class PillButton : Control
    {
        public string LabelText = "";
        public Color TextColor = Color.FromArgb(203, 213, 225);
        public Color FillColor = Color.FromArgb(32, 37, 50);
        public Color HoverColor = Color.FromArgb(44, 52, 70);
        public Color BorderColor = Color.FromArgb(56, 66, 86);
        public float FontSize = 8.3f;
        public int Radius = 7;

        private bool _hover;
        public PillButton()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            Cursor = Cursors.Hand;
            BackColor = Color.Transparent;
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new Rectangle(0, 0, Width - 1, Height - 1);
            using (var path = DrawHelper.RoundedRect(r, Radius))
            using (var b = new SolidBrush(_hover && Enabled ? HoverColor : FillColor))
            using (var p = new Pen(BorderColor, 1f))
            {
                g.FillPath(b, path);
                g.DrawPath(p, path);
            }
            using (var f = new Font("Segoe UI", FontSize, FontStyle.Bold, GraphicsUnit.Point))
            {
                Color tc = Enabled ? TextColor : Color.FromArgb(100, 116, 139);
                TextRenderer.DrawText(g, LabelText, f, r, tc, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            }
        }
    }

    internal class MainForm : Form
    {
        private const string RegPath = @"Software\WinTunerApp";
        private const string AfterburnerDownloadUrl = "https://www.msi.com/Landing/afterburner/graphics-cards";
        private const int PresetSchemaVersion = 1;

        private const int BaseWidth = 516;
        private const int CompactHeight = 708;
        private const int ExpandedHeight = 898;

        private readonly float dpiScale;
        private readonly bool simulateNoAb;

        private PerformanceCounter perfCounter;
        private PerformanceCounter utilCounter;
        private readonly System.Windows.Forms.Timer liveTimer;
        private int tickCount;
        private bool advancedOpen;
        private bool suppressEvents;
        private bool testingLoad;
        private bool checkingGpu;
        private bool dnsBusy;
        private bool gpuBusy;

        // Top cards & language toggle
        private Label lblHardwareHeader;
        private PillButton btnLangToggle;
        private Label lblCpuTopTitle;
        private Label lblCpuGHz;
        private Label lblCpuLoad;
        private Label lblCpuDetail;
        private Label lblGpuHeader;
        private Label lblGpuBadge;
        private Label lblGpuDetail;
        private PillButton btnMeasureGpu;

        // Section labels & quick offset buttons (for live VI/EN switching)
        private Label lblComboSection;
        private Label lblCpuSection;
        private Label lblCustomTitle;
        private Label lblCustomNote;
        private Label lblDnsSection;
        private Label lblAdvPctHelp;
        private Label lblAdvBoost;
        private Label lblAdvOverlay;
        private PillButton btnApplyPct;
        private PillButton[] btnQuickOffsets = new PillButton[4];

        // Combo tiles
        private SelectTile tileComboGame;
        private SelectTile tileComboOffice;
        private SelectTile tileComboDefault;

        // CPU tiles
        private SelectTile tileCpuOffice;
        private SelectTile tileCpuGame;
        private SelectTile tileCpuBalanced;
        private SelectTile tileCpuFull;

        // GPU section (Ready controls vs Warning banner)
        private Label lblGpuSectionTitle;
        private Label lnkOpenAb;
        private SelectTile[] tileGpuProfiles = new SelectTile[5];
        private SelectTile tileGpuSleep;
        private RoundedCard cardCustomGpu;
        private Label lblCustomInfo;
        private ComboBox cmbCustomMv;
        private NumericUpDown numCustomMhz;
        private NumericUpDown numCustomMem;
        private PillButton btnApplyCustom;
        private List<VfCurveManager.VfPoint> voltagePoints = new List<VfCurveManager.VfPoint>();
        private int lastCustomOffset = VfCurveManager.SafeCommunityOffsetMhz;

        // GPU Warning Card (shown when Afterburner missing / No NVIDIA / No [Defaults])
        private RoundedCard cardGpuWarning;
        private Label lblWarnTitle;
        private Label lblWarnDesc;
        private PillButton btnWarnAction;
        private PillButton btnWarnBrowse;
        private PillButton btnWarnRecheck;

        // Network / DNS selector
        private Label lblDnsBadge;
        private RoundedCard cardDns;
        private ComboBox cmbDns;
        private PillButton btnApplyDns;
        private PillButton btnResetDns;
        private bool dnsComboInitialized;

        // Utility & Advanced
        private PillButton btnAdvToggle;
        private PillButton btnTestCpu;
        private RoundedCard cardAdvanced;
        private TrackBar sliderPct;
        private Label lblSliderVal;
        private ComboBox cmbBoost;
        private ComboBox cmbOverlay;
        private CheckBox chkDC;
        private Label lblStatus;
        private Label dummyFocus;

        private readonly Color bgMain      = Color.FromArgb(15, 17, 23);
        private readonly Color accentCyan  = Color.FromArgb(56, 189, 248);
        private readonly Color fillCyan    = Color.FromArgb(14, 52, 78);
        private readonly Color accentGreen = Color.FromArgb(34, 197, 94);
        private readonly Color fillGreen   = Color.FromArgb(16, 58, 42);
        private readonly Color accentAmber = Color.FromArgb(245, 158, 11);
        private readonly Color fillAmber   = Color.FromArgb(66, 44, 14);
        private readonly Color accentPurple= Color.FromArgb(192, 132, 252);
        private readonly Color fillPurple  = Color.FromArgb(52, 26, 78);
        private readonly Color accentRed   = Color.FromArgb(248, 113, 113);
        private readonly Color textWhite   = Color.FromArgb(241, 245, 249);
        private readonly Color textMuted   = Color.FromArgb(148, 163, 184);

        private static readonly string[] BoostLabelsVi = new[]
        {
            "0 — Tắt Turbo Boost (Chạy xung gốc · Cực mát)",
            "1 — Bật cơ bản (Enabled)",
            "2 — Mặc định Windows (Aggressive)",
            "3 — Tiết kiệm thông minh (Efficient)",
            "4 — Cân bằng hiệu quả (Eff. Aggressive)"
        };

        private static readonly string[] BoostLabelsEn = new[]
        {
            "0 — Disabled (Base clock · Ultra cool)",
            "1 — Enabled",
            "2 — Aggressive (Windows Default)",
            "3 — Efficient Enabled (Smart cool)",
            "4 — Efficient Aggressive (Balanced)"
        };

        private static readonly string[] OverlayLabelsVi = new[]
        {
            "Tiết kiệm điện (Best Power Efficiency)",
            "Cân bằng (Balanced)",
            "Hiệu năng cao (Best Performance)"
        };

        private static readonly string[] OverlayLabelsEn = new[]
        {
            "Best Power Efficiency",
            "Balanced",
            "Best Performance"
        };

        private string[] BoostLabels { get { return I18n.En ? BoostLabelsEn : BoostLabelsVi; } }
        private string[] OverlayLabels { get { return I18n.En ? OverlayLabelsEn : OverlayLabelsVi; } }

        public MainForm(bool simNoAb)
        {
            simulateNoAb = simNoAb;
            I18n.Init();
            using (Graphics g = CreateGraphics()) dpiScale = g.DpiX / 96f;

            HardwareInfo.Detect(simulateNoAb);
            VfCurveManager.Reload();

            try
            {
                perfCounter = new PerformanceCounter("Processor Information", "% Processor Performance", "_Total");
                utilCounter = new PerformanceCounter("Processor Information", "% Processor Utility", "_Total");
                perfCounter.NextValue();
                utilCounter.NextValue();
            }
            catch { perfCounter = null; utilCounter = null; }

            BuildUI();

            liveTimer = new System.Windows.Forms.Timer();
            liveTimer.Interval = 900;
            liveTimer.Tick += LiveTimer_Tick;

            Load += (s, e) =>
            {
                NativePower.EnableDarkTitleBar(Handle);
                ApplyGpuAvailabilityUI();
                LoadSavedCustomInputs();
                ApplyLanguage();
                RefreshAllStates();
                ActiveControl = dummyFocus;
                liveTimer.Start();
            };

            FormClosed += (s, e) =>
            {
                liveTimer.Stop();
                liveTimer.Dispose();
                if (perfCounter != null) perfCounter.Dispose();
                if (utilCounter != null) utilCounter.Dispose();
            };
        }

        private int S(int px) { return (int)Math.Round(px * dpiScale); }
        private Font F(float pt, FontStyle st = FontStyle.Regular) { return new Font("Segoe UI", pt, st, GraphicsUnit.Point); }

        private Label MakeLabel(string text, int x, int y, float pt, FontStyle st, Color col, int w = 0, int h = 0)
        {
            var l = new Label
            {
                Text = text,
                Font = F(pt, st),
                ForeColor = col,
                BackColor = Color.Transparent,
                Location = new Point(S(x), S(y)),
                UseMnemonic = false
            };
            if (w > 0 && h > 0) l.Size = new Size(S(w), S(h));
            else l.AutoSize = true;
            return l;
        }

        private SelectTile MakeTile(string title, string sub, int x, int y, int w, int h, Color fill, Color border)
        {
            return new SelectTile
            {
                Title = title,
                Subtitle = sub,
                Location = new Point(S(x), S(y)),
                Size = new Size(S(w), S(h)),
                AccentFill = fill,
                AccentBorder = border,
                Dpi = dpiScale,
                Radius = S(9)
            };
        }

        private void BuildUI()
        {
            Text = "WinTuner — CPU · GPU · DNS";
            ClientSize = new Size(S(BaseWidth), S(CompactHeight));
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            BackColor = bgMain;
            ForeColor = textWhite;
            DoubleBuffered = true;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            dummyFocus = new Label { Location = new Point(-10, -10), Size = new Size(1, 1) };
            Controls.Add(dummyFocus);

            double baseGHz = HardwareInfo.CpuBaseMhz / 1000.0;
            double coolGHz = baseGHz * 0.80;

            // Header
            Controls.Add(MakeLabel("WinTuner", 18, 10, 13.5f, FontStyle.Bold, textWhite));
            lblHardwareHeader = MakeLabel(
                HardwareInfo.CpuName + "  ·  " + HardwareInfo.GpuName,
                116, 16, 8.0f, FontStyle.Regular, textMuted, 324, 18);
            lblHardwareHeader.TextAlign = ContentAlignment.MiddleRight;
            Controls.Add(lblHardwareHeader);

            btnLangToggle = new PillButton
            {
                LabelText = I18n.En ? "VI" : "EN",
                Location = new Point(S(448), S(12)),
                Size = new Size(S(50), S(22)),
                TextColor = accentCyan,
                BorderColor = accentCyan,
                FontSize = 7.9f,
                Radius = S(6)
            };
            btnLangToggle.Click += (s, e) =>
            {
                I18n.Toggle();
                ApplyLanguage();
                ApplyGpuAvailabilityUI();
                UpdateCustomInfoLabel(false);
                RefreshAllStates();
                SetStatus(true, I18n.T("✓ Đã chuyển sang Tiếng Việt.", "✓ Switched language to English."));
            };
            Controls.Add(btnLangToggle);

            // ===== 2 LIVE STATUS CARDS =====
            var cardCpuTop = new RoundedCard { Location = new Point(S(18), S(44)), Size = new Size(S(234), S(72)), Radius = S(10) };
            Controls.Add(cardCpuTop);

            lblCpuTopTitle = MakeLabel("CPU HIỆN TẠI", 12, 7, 7.6f, FontStyle.Bold, textMuted);
            cardCpuTop.Controls.Add(lblCpuTopTitle);
            lblCpuGHz = MakeLabel("--- GHz", 11, 23, 15.2f, FontStyle.Bold, accentCyan, 140, 28);
            lblCpuLoad = MakeLabel("--%", 166, 30, 9.2f, FontStyle.Bold, textMuted, 56, 20);
            lblCpuLoad.TextAlign = ContentAlignment.MiddleRight;
            lblCpuDetail = MakeLabel("...", 12, 50, 7.8f, FontStyle.Regular, textMuted, 210, 16);
            cardCpuTop.Controls.AddRange(new Control[] { lblCpuGHz, lblCpuLoad, lblCpuDetail });

            var cardGpuTop = new RoundedCard { Location = new Point(S(264), S(44)), Size = new Size(S(234), S(72)), Radius = S(10) };
            Controls.Add(cardGpuTop);

            lblGpuHeader = MakeLabel("GPU · " + HardwareInfo.GpuName, 12, 7, 7.5f, FontStyle.Bold, textMuted, 162, 16);
            cardGpuTop.Controls.Add(lblGpuHeader);
            btnMeasureGpu = new PillButton
            {
                LabelText = "Đo",
                Location = new Point(S(178), S(6)),
                Size = new Size(S(46), S(21)),
                TextColor = accentCyan,
                Radius = S(6)
            };
            btnMeasureGpu.Click += (s, e) => CheckGpuOnce();
            cardGpuTop.Controls.Add(btnMeasureGpu);

            lblGpuBadge = MakeLabel("● ...", 12, 27, 9.4f, FontStyle.Bold, accentAmber, 212, 22);
            lblGpuDetail = MakeLabel("", 12, 50, 7.8f, FontStyle.Regular, textMuted, 212, 16);
            cardGpuTop.Controls.AddRange(new Control[] { lblGpuBadge, lblGpuDetail });

            // ===== SECTION 1: COMBO 1-CLICK =====
            lblComboSection = MakeLabel("CHẾ ĐỘ NHANH (CẢ MÁY)", 20, 126, 8.0f, FontStyle.Bold, textMuted);
            Controls.Add(lblComboSection);

            tileComboGame    = MakeTile("Chơi Game Mát", string.Format("~{0:0.0} GHz + GPU P3", baseGHz), 18,  144, 153, 48, fillGreen, accentGreen);
            tileComboOffice  = MakeTile("Office & Pin",  string.Format("~{0:0.0} GHz + Ngủ", coolGHz),    181, 144, 153, 48, fillCyan,  accentCyan);
            tileComboDefault = MakeTile("Mặc định hãng", "Full CPU + Ngủ GPU",                            344, 144, 153, 48, fillAmber, accentAmber);

            tileComboGame.Click += (s, e) =>
            {
                ApplyCpuPreset(100, 0, NativePower.OVERLAY_BALANCED, true);
                if (VfCurveManager.State == GpuSupportState.Ready)
                {
                    var p3 = VfCurveManager.AutoPresets[2];
                    ApplyGpuAutoProfile(3, true, string.Format(
                        I18n.T("✓ Chơi Game Mát: CPU ~{0:0.0} GHz + GPU P3 ({1} mV · {2} MHz).",
                               "✓ Cool Gaming active: CPU ~{0:0.0} GHz + GPU P3 ({1} mV · {2} MHz)."),
                        baseGHz, p3.TargetMv, p3.TargetMhz));
                }
                else
                {
                    RefreshAllStates();
                    lblStatus.Text = string.Format(
                        I18n.T("✓ Đã đặt CPU ~{0:0.0} GHz (GPU chưa sẵn sàng).",
                               "✓ CPU set to ~{0:0.0} GHz (GPU tuning not ready yet)."), baseGHz);
                    lblStatus.ForeColor = accentAmber;
                }
            };
            tileComboOffice.Click += (s, e) =>
            {
                ApplyCpuPreset(80, 0, NativePower.OVERLAY_EFFICIENCY, true);
                CloseAfterburner(true);
                RefreshAllStates();
                SetStatus(true, string.Format(
                    I18n.T("✓ Đã bật Office & Pin: CPU ~{0:0.0} GHz + đóng Afterburner cho GPU ngủ.",
                           "✓ Office & Battery active: CPU ~{0:0.0} GHz + Afterburner closed (GPU sleep)."), coolGHz));
            };
            tileComboDefault.Click += (s, e) =>
            {
                ApplyCpuPreset(100, 2, NativePower.OVERLAY_PERFORMANCE, true);
                CloseAfterburner(true);
                RefreshAllStates();
                SetStatus(true, I18n.T("✓ Đã trả về Mặc định hãng: CPU Full Turbo + đóng Afterburner.",
                                       "✓ Restored Factory Default: CPU Full Turbo + Afterburner closed."));
            };
            Controls.AddRange(new Control[] { tileComboGame, tileComboOffice, tileComboDefault });

            // ===== SECTION 2: CPU =====
            lblCpuSection = MakeLabel("CPU — CHẾ ĐỘ XUNG NHỊP", 20, 202, 8.0f, FontStyle.Bold, textMuted);
            Controls.Add(lblCpuSection);

            tileCpuOffice   = MakeTile("Siêu mát",      string.Format("~{0:0.0} GHz · Office", coolGHz),   18,  220, 234, 48, fillCyan, accentCyan);
            tileCpuGame     = MakeTile("Mát & Game",    string.Format("~{0:0.0} GHz · Tắt Boost", baseGHz), 264, 220, 234, 48, fillCyan, accentCyan);
            tileCpuBalanced = MakeTile("Cân bằng mát",  "Boost thông minh · Êm",                           18,  274, 234, 48, fillCyan, accentCyan);
            tileCpuFull     = MakeTile("Mặc định hãng", "Full Turbo · Gốc Windows",                        264, 274, 234, 48, fillAmber, accentAmber);

            tileCpuOffice.Click   += (s, e) => { ApplyCpuPreset(80,  0, NativePower.OVERLAY_EFFICIENCY, false); SetStatus(true, string.Format(I18n.T("✓ CPU: Siêu mát (~{0:0.0} GHz). Tắt app vẫn giữ nguyên.", "✓ CPU: Ultra Cool (~{0:0.0} GHz). Persists after closing."), coolGHz)); };
            tileCpuGame.Click     += (s, e) => { ApplyCpuPreset(100, 0, NativePower.OVERLAY_BALANCED,   false); SetStatus(true, string.Format(I18n.T("✓ CPU: Mát & Game (~{0:0.0} GHz, tắt Turbo Boost).", "✓ CPU: Cool & Gaming (~{0:0.0} GHz, Turbo Boost off)."), baseGHz)); };
            tileCpuBalanced.Click += (s, e) => { ApplyCpuPreset(100, 3, NativePower.OVERLAY_EFFICIENCY, false); SetStatus(true, I18n.T("✓ CPU: Cân bằng mát (Efficient Boost + Tiết kiệm điện).", "✓ CPU: Balanced Cool (Efficient Boost + Power Efficiency).")); };
            tileCpuFull.Click     += (s, e) => { ApplyCpuPreset(100, 2, NativePower.OVERLAY_PERFORMANCE,false); SetStatus(true, I18n.T("✓ CPU: Mặc định hãng (Full Turbo).", "✓ CPU: Factory Default (Full Turbo).")); };

            Controls.AddRange(new Control[] { tileCpuOffice, tileCpuGame, tileCpuBalanced, tileCpuFull });

            // ===== SECTION 3: GPU — AUTO 5 PROFILES + MANUAL UV/OC =====
            lblGpuSectionTitle = MakeLabel("GPU — 5 PROFILE TỰ ĐỘNG (" + HardwareInfo.GpuName + ")", 20, 334, 8.0f, FontStyle.Bold, textMuted, 355, 16);
            Controls.Add(lblGpuSectionTitle);

            lnkOpenAb = MakeLabel("Mở Afterburner ↗", 380, 333, 8.0f, FontStyle.Bold, accentCyan, 118, 16);
            lnkOpenAb.TextAlign = ContentAlignment.MiddleRight;
            lnkOpenAb.Cursor = Cursors.Hand;
            lnkOpenAb.Click += (s, e) => OpenAfterburnerUi();
            Controls.Add(lnkOpenAb);

            int[] gx = new[] { 18, 181, 344, 18, 181 };
            int[] gy = new[] { 352, 352, 352, 406, 406 };
            for (int i = 0; i < 5; i++)
            {
                Color fCol = (i == 4) ? fillPurple : fillGreen;
                Color bCol = (i == 4) ? accentPurple : accentGreen;
                var tile = MakeTile("P" + (i + 1), "--- mV · --- MHz", gx[i], gy[i], 153, 48, fCol, bCol);
                int slotNum = i + 1;
                tile.Click += (s, e) => ApplyGpuAutoProfile(slotNum, false, null);
                tileGpuProfiles[i] = tile;
                Controls.Add(tile);
            }

            tileGpuSleep = MakeTile("Tắt / Ngủ GPU", "Đóng MSI Afterburner", 344, 406, 153, 48, fillAmber, accentAmber);
            tileGpuSleep.Click += (s, e) => CloseAfterburner(false);
            Controls.Add(tileGpuSleep);

            // Custom GPU UV + OC Card
            cardCustomGpu = new RoundedCard
            {
                Location = new Point(S(18), S(462)),
                Size = new Size(S(480), S(90)),
                Radius = S(10)
            };
            Controls.Add(cardCustomGpu);

            lblCustomTitle = MakeLabel("CHỈNH TAY UV / OC", 12, 8, 7.8f, FontStyle.Bold, accentPurple);
            cardCustomGpu.Controls.Add(lblCustomTitle);
            lblCustomInfo = MakeLabel("...", 132, 8, 7.8f, FontStyle.Bold, accentGreen, 336, 16);
            lblCustomInfo.TextAlign = ContentAlignment.MiddleRight;
            cardCustomGpu.Controls.Add(lblCustomInfo);

            cardCustomGpu.Controls.Add(MakeLabel("mV:", 12, 33, 8.2f, FontStyle.Bold, textMuted));
            cmbCustomMv = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                BackColor = Color.FromArgb(34, 40, 54),
                ForeColor = textWhite,
                FlatStyle = FlatStyle.Flat,
                Font = F(8.5f, FontStyle.Bold),
                Location = new Point(S(38), S(29)),
                Size = new Size(S(78), S(24))
            };
            cmbCustomMv.SelectedIndexChanged += (s, e) => OnCustomMvChanged();
            cardCustomGpu.Controls.Add(cmbCustomMv);

            cardCustomGpu.Controls.Add(MakeLabel("Core:", 124, 33, 8.2f, FontStyle.Bold, textMuted));
            numCustomMhz = new NumericUpDown
            {
                Minimum = 1000,
                Maximum = 3500,
                Increment = 15,
                Value = 2200,
                BackColor = Color.FromArgb(34, 40, 54),
                ForeColor = textWhite,
                BorderStyle = BorderStyle.FixedSingle,
                Font = F(8.6f, FontStyle.Bold),
                Location = new Point(S(159), S(30)),
                Size = new Size(S(64), S(23))
            };
            numCustomMhz.ValueChanged += (s, e) => UpdateCustomInfoLabel(true);
            cardCustomGpu.Controls.Add(numCustomMhz);

            cardCustomGpu.Controls.Add(MakeLabel("VRAM:", 231, 33, 8.2f, FontStyle.Bold, textMuted));
            numCustomMem = new NumericUpDown
            {
                Minimum = -500,
                Maximum = 2000,
                Increment = 50,
                Value = 0,
                BackColor = Color.FromArgb(34, 40, 54),
                ForeColor = textWhite,
                BorderStyle = BorderStyle.FixedSingle,
                Font = F(8.6f, FontStyle.Bold),
                Location = new Point(S(273), S(30)),
                Size = new Size(S(64), S(23))
            };
            numCustomMem.ValueChanged += (s, e) => UpdateCustomInfoLabel(false);
            cardCustomGpu.Controls.Add(numCustomMem);

            btnApplyCustom = new PillButton
            {
                LabelText = "Áp dụng UV/OC",
                Location = new Point(S(348), S(28)),
                Size = new Size(S(120), S(26)),
                FillColor = Color.FromArgb(88, 28, 135),
                HoverColor = Color.FromArgb(107, 33, 168),
                BorderColor = accentPurple,
                TextColor = textWhite,
                FontSize = 8.4f,
                Radius = S(6)
            };
            btnApplyCustom.Click += (s, e) => ApplyCustomGpuCurve();
            cardCustomGpu.Controls.Add(btnApplyCustom);

            btnQuickOffsets[0] = AddQuickOffsetButton("Gốc +0",     0,   12,  60, 56);
            btnQuickOffsets[1] = AddQuickOffsetButton("+120 Êm",    120, 74,  60, 66);
            btnQuickOffsets[2] = AddQuickOffsetButton("+150 Chuẩn", 150, 146, 60, 74);
            btnQuickOffsets[3] = AddQuickOffsetButton("+180 Mạnh",  180, 226, 60, 72);

            lblCustomNote = MakeLabel("Giữ nguyên 5P gốc", 302, 63, 7.5f, FontStyle.Regular, textMuted, 166, 16);
            lblCustomNote.TextAlign = ContentAlignment.MiddleRight;
            cardCustomGpu.Controls.Add(lblCustomNote);

            // ===== GPU WARNING BANNER =====
            cardGpuWarning = new RoundedCard
            {
                Location = new Point(S(18), S(352)),
                Size = new Size(S(480), S(200)),
                FillColor = Color.FromArgb(36, 28, 20),
                BorderColor = accentAmber,
                Radius = S(10),
                Visible = false
            };
            Controls.Add(cardGpuWarning);

            lblWarnTitle = MakeLabel("", 18, 18, 10.6f, FontStyle.Bold, accentAmber, 444, 24);
            lblWarnDesc  = MakeLabel("", 18, 48, 8.6f, FontStyle.Regular, textWhite, 444, 82);
            btnWarnAction = new PillButton
            {
                LabelText = "Tải Afterburner ↗",
                Location = new Point(S(18), S(142)),
                Size = new Size(S(164), S(34)),
                FillColor = Color.FromArgb(14, 116, 144),
                HoverColor = Color.FromArgb(8, 145, 178),
                BorderColor = accentCyan,
                TextColor = textWhite,
                FontSize = 8.5f,
                Radius = S(7)
            };
            btnWarnAction.Click += (s, e) => OnWarningActionClick();

            btnWarnBrowse = new PillButton
            {
                LabelText = "📂 Chọn file .exe...",
                Location = new Point(S(190), S(142)),
                Size = new Size(S(156), S(34)),
                FillColor = Color.FromArgb(46, 36, 66),
                HoverColor = Color.FromArgb(62, 48, 88),
                BorderColor = accentPurple,
                TextColor = textWhite,
                FontSize = 8.5f,
                Radius = S(7)
            };
            btnWarnBrowse.Click += (s, e) => BrowseForAfterburner();

            btnWarnRecheck = new PillButton
            {
                LabelText = "↻ Kiểm tra",
                Location = new Point(S(354), S(142)),
                Size = new Size(S(108), S(34)),
                TextColor = accentAmber,
                BorderColor = accentAmber,
                FontSize = 8.5f,
                Radius = S(7)
            };
            btnWarnRecheck.Click += (s, e) => RecheckHardware();

            cardGpuWarning.Controls.AddRange(new Control[] { lblWarnTitle, lblWarnDesc, btnWarnAction, btnWarnBrowse, btnWarnRecheck });

            // ===== SECTION 4: NETWORK & DNS =====
            lblDnsSection = MakeLabel("MẠNG & DNS — WI-FI · LAN · USB", 20, 562, 8.0f, FontStyle.Bold, textMuted);
            Controls.Add(lblDnsSection);

            lblDnsBadge = MakeLabel("● ...", 252, 561, 8.0f, FontStyle.Bold, textMuted, 246, 18);
            lblDnsBadge.TextAlign = ContentAlignment.MiddleRight;
            Controls.Add(lblDnsBadge);

            cardDns = new RoundedCard
            {
                Location = new Point(S(18), S(580)),
                Size = new Size(S(480), S(48)),
                Radius = S(10)
            };
            Controls.Add(cardDns);

            cardDns.Controls.Add(MakeLabel("DNS:", 12, 15, 8.4f, FontStyle.Bold, textMuted));
            cmbDns = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                BackColor = Color.FromArgb(34, 40, 54),
                ForeColor = textWhite,
                FlatStyle = FlatStyle.Flat,
                Font = F(8.5f, FontStyle.Bold),
                Location = new Point(S(48), S(12)),
                Size = new Size(S(232), S(24))
            };
            foreach (var pr in DnsHelper.Presets) cmbDns.Items.Add(pr.Label);
            cmbDns.SelectedIndex = 0;
            cardDns.Controls.Add(cmbDns);

            btnApplyDns = new PillButton
            {
                LabelText = "Áp dụng",
                Location = new Point(S(288), S(11)),
                Size = new Size(S(84), S(26)),
                FillColor = Color.FromArgb(14, 116, 144),
                HoverColor = Color.FromArgb(8, 145, 178),
                BorderColor = accentCyan,
                TextColor = textWhite,
                FontSize = 8.4f,
                Radius = S(6)
            };
            btnApplyDns.Click += (s, e) => ApplyDnsMode(false);
            cardDns.Controls.Add(btnApplyDns);

            btnResetDns = new PillButton
            {
                LabelText = "Mặc định ISP",
                Location = new Point(S(380), S(11)),
                Size = new Size(S(88), S(26)),
                TextColor = accentAmber,
                BorderColor = accentAmber,
                FontSize = 8.0f,
                Radius = S(6)
            };
            btnResetDns.Click += (s, e) => ApplyDnsMode(true);
            cardDns.Controls.Add(btnResetDns);

            // ===== UTILITY ROW =====
            btnAdvToggle = new PillButton
            {
                LabelText = "⚙ Tinh chỉnh CPU nâng cao ▾",
                Location = new Point(S(18), S(638)),
                Size = new Size(S(234), S(28)),
                TextColor = textMuted,
                Radius = S(7)
            };
            btnAdvToggle.Click += (s, e) => ToggleAdvanced();

            btnTestCpu = new PillButton
            {
                LabelText = "Test tải CPU 2s",
                Location = new Point(S(264), S(638)),
                Size = new Size(S(234), S(28)),
                TextColor = accentCyan,
                Radius = S(7)
            };
            btnTestCpu.Click += (s, e) => RunQuickLoadTest();

            Controls.AddRange(new Control[] { btnAdvToggle, btnTestCpu });

            // ===== COLLAPSIBLE ADVANCED CPU PANEL =====
            cardAdvanced = new RoundedCard
            {
                Location = new Point(S(18), S(676)),
                Size = new Size(S(480), S(174)),
                Radius = S(10),
                Visible = false
            };
            Controls.Add(cardAdvanced);

            lblAdvPctHelp = MakeLabel("", 12, 10, 8.0f, FontStyle.Regular, textMuted);
            cardAdvanced.Controls.Add(lblAdvPctHelp);

            sliderPct = new TrackBar
            {
                AutoSize = false,
                Minimum = 50,
                Maximum = 100,
                Value = 100,
                TickFrequency = 5,
                Location = new Point(S(8), S(30)),
                Size = new Size(S(294), S(32)),
                BackColor = Color.FromArgb(24, 28, 37)
            };
            sliderPct.Scroll += (s, e) => lblSliderVal.Text = sliderPct.Value + "%";
            cardAdvanced.Controls.Add(sliderPct);

            lblSliderVal = MakeLabel("100%", 310, 34, 11.5f, FontStyle.Bold, accentCyan, 56, 24);
            cardAdvanced.Controls.Add(lblSliderVal);

            btnApplyPct = new PillButton
            {
                LabelText = "Áp dụng",
                Location = new Point(S(378), S(31)),
                Size = new Size(S(88), S(28)),
                FillColor = Color.FromArgb(14, 116, 144),
                HoverColor = Color.FromArgb(8, 145, 178),
                BorderColor = accentCyan,
                TextColor = textWhite,
                Radius = S(6)
            };
            btnApplyPct.Click += (s, e) =>
            {
                bool ok = NativePower.WriteThrottleMax((uint)sliderPct.Value, chkDC.Checked);
                RefreshAllStates();
                SetStatus(ok, ok
                    ? string.Format(I18n.T("✓ Đã đặt CPU Max = {0}%.", "✓ Set CPU Max State = {0}%."), sliderPct.Value)
                    : I18n.T("✗ Lỗi đặt CPU Max.", "✗ Failed to set CPU Max."));
            };
            cardAdvanced.Controls.Add(btnApplyPct);

            lblAdvBoost = MakeLabel("Turbo Boost:", 12, 82, 8.5f, FontStyle.Regular, textMuted);
            cardAdvanced.Controls.Add(lblAdvBoost);
            cmbBoost = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                BackColor = Color.FromArgb(34, 40, 54),
                ForeColor = textWhite,
                FlatStyle = FlatStyle.Flat,
                Font = F(8.5f),
                Location = new Point(S(102), S(78)),
                Size = new Size(S(364), S(24))
            };
            cmbBoost.Items.AddRange(BoostLabels);
            cmbBoost.SelectedIndexChanged += (s, e) =>
            {
                if (suppressEvents || cmbBoost.SelectedIndex < 0) return;
                uint mode = (uint)cmbBoost.SelectedIndex;
                bool ok = NativePower.WriteBoostMode(mode, chkDC.Checked);
                ActiveControl = dummyFocus;
                RefreshAllStates();
                SetStatus(ok, ok ? ("✓ Turbo Boost → " + BoostLabels[mode]) : I18n.T("✗ Lỗi đổi Turbo Boost.", "✗ Failed to change Turbo Boost."));
            };
            cardAdvanced.Controls.Add(cmbBoost);

            lblAdvOverlay = MakeLabel("Nguồn Win:", 12, 116, 8.5f, FontStyle.Regular, textMuted);
            cardAdvanced.Controls.Add(lblAdvOverlay);
            cmbOverlay = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                BackColor = Color.FromArgb(34, 40, 54),
                ForeColor = textWhite,
                FlatStyle = FlatStyle.Flat,
                Font = F(8.5f),
                Location = new Point(S(102), S(112)),
                Size = new Size(S(364), S(24))
            };
            cmbOverlay.Items.AddRange(OverlayLabels);
            cmbOverlay.SelectedIndexChanged += (s, e) =>
            {
                if (suppressEvents || cmbOverlay.SelectedIndex < 0) return;
                Guid target = cmbOverlay.SelectedIndex == 0 ? NativePower.OVERLAY_EFFICIENCY
                            : cmbOverlay.SelectedIndex == 1 ? NativePower.OVERLAY_BALANCED
                            : NativePower.OVERLAY_PERFORMANCE;
                bool ok = NativePower.SetOverlay(target);
                ActiveControl = dummyFocus;
                RefreshAllStates();
                SetStatus(ok, ok
                    ? (I18n.T("✓ Nguồn Windows → ", "✓ Windows Power → ") + OverlayLabels[cmbOverlay.SelectedIndex])
                    : I18n.T("✗ Lỗi đổi Nguồn Windows.", "✗ Failed to change Windows Power."));
            };
            cardAdvanced.Controls.Add(cmbOverlay);

            chkDC = new CheckBox
            {
                Text = "Áp dụng cho cả khi dùng pin (DC)",
                Checked = true,
                Font = F(8.2f),
                ForeColor = textMuted,
                BackColor = Color.FromArgb(24, 28, 37),
                Location = new Point(S(12), S(146)),
                AutoSize = true
            };
            cardAdvanced.Controls.Add(chkDC);

            // Footer status
            lblStatus = MakeLabel("", 20, 676, 8.0f, FontStyle.Regular, textMuted, 478, 18);
            Controls.Add(lblStatus);
            UpdateFormLayout();
        }

        private void ApplyLanguage()
        {
            double baseGHz = HardwareInfo.CpuBaseMhz / 1000.0;
            double coolGHz = baseGHz * 0.80;

            btnLangToggle.LabelText = I18n.En ? "🌐 VI" : "🌐 EN";
            btnLangToggle.Invalidate();

            lblCpuTopTitle.Text = I18n.T("CPU HIỆN TẠI", "CPU LIVE");
            btnMeasureGpu.LabelText = I18n.T("Đo", "Check");
            btnMeasureGpu.Invalidate();
            if (VfCurveManager.State == GpuSupportState.Ready && (string.IsNullOrEmpty(lblGpuDetail.Text) || lblGpuDetail.Text.Contains("°C / MHz")))
                lblGpuDetail.Text = I18n.T("Bấm 'Đo' để xem °C / MHz / W", "Click 'Check' for °C / MHz / W");

            lblComboSection.Text = I18n.T("CHẾ ĐỘ NHANH (CẢ MÁY)", "QUICK PRESETS (SYSTEM)");
            tileComboGame.Title       = I18n.T("Chơi Game Mát", "Cool Gaming");
            tileComboGame.Subtitle    = string.Format("~{0:0.0} GHz + GPU P3", baseGHz);
            tileComboOffice.Title     = I18n.T("Office & Pin", "Office & Battery");
            tileComboOffice.Subtitle  = string.Format(I18n.T("~{0:0.0} GHz + Ngủ", "~{0:0.0} GHz + Sleep"), coolGHz);
            tileComboDefault.Title    = I18n.T("Mặc định hãng", "Factory Default");
            tileComboDefault.Subtitle = I18n.T("Full CPU + Ngủ GPU", "Full CPU + Sleep GPU");
            tileComboGame.Invalidate(); tileComboOffice.Invalidate(); tileComboDefault.Invalidate();

            lblCpuSection.Text = I18n.T("CPU — CHẾ ĐỘ XUNG NHỊP", "CPU — CLOCK MODES");
            tileCpuOffice.Title      = I18n.T("Siêu mát", "Ultra Cool");
            tileCpuOffice.Subtitle   = string.Format("~{0:0.0} GHz · Office", coolGHz);
            tileCpuGame.Title        = I18n.T("Mát & Game", "Cool & Gaming");
            tileCpuGame.Subtitle     = string.Format(I18n.T("~{0:0.0} GHz · Tắt Boost", "~{0:0.0} GHz · No Boost"), baseGHz);
            tileCpuBalanced.Title    = I18n.T("Cân bằng mát", "Balanced Cool");
            tileCpuBalanced.Subtitle = I18n.T("Boost thông minh · Êm", "Smart Boost · Quiet");
            tileCpuFull.Title        = I18n.T("Mặc định hãng", "Factory Default");
            tileCpuFull.Subtitle     = I18n.T("Full Turbo · Gốc Windows", "Full Turbo · Stock");
            tileCpuOffice.Invalidate(); tileCpuGame.Invalidate(); tileCpuBalanced.Invalidate(); tileCpuFull.Invalidate();

            lblGpuSectionTitle.Text = I18n.T("GPU — 5 PROFILE TỰ ĐỘNG (", "GPU — 5 AUTO PROFILES (") + HardwareInfo.GpuName + ")";
            lnkOpenAb.Text = I18n.T("Mở Afterburner ↗", "Open Afterburner ↗");
            tileGpuSleep.Title    = I18n.T("Tắt / Ngủ GPU", "Stop / Sleep GPU");
            tileGpuSleep.Subtitle = I18n.T("Đóng MSI Afterburner", "Close MSI Afterburner");
            tileGpuSleep.Invalidate();

            lblCustomTitle.Text = I18n.T("CHỈNH TAY UV / OC", "MANUAL UV / OC");
            btnApplyCustom.LabelText = I18n.T("Áp dụng UV/OC", "Apply UV/OC");
            btnApplyCustom.Invalidate();
            btnQuickOffsets[0].LabelText = I18n.T("Gốc +0", "Stock +0");
            btnQuickOffsets[1].LabelText = I18n.T("+120 Êm", "+120 Safe");
            btnQuickOffsets[2].LabelText = I18n.T("+150 Chuẩn", "+150 Sweet");
            btnQuickOffsets[3].LabelText = I18n.T("+180 Mạnh", "+180 High");
            foreach (var b in btnQuickOffsets) b.Invalidate();
            lblCustomNote.Text = I18n.T("Giữ nguyên 5P gốc", "Keeps 5 defaults");

            lblDnsSection.Text = I18n.T("MẠNG & DNS — WI-FI · LAN · USB", "NETWORK & DNS — WI-FI · LAN · USB");
            int prevDns = Math.Max(0, cmbDns.SelectedIndex);
            cmbDns.Items.Clear();
            foreach (var pr in DnsHelper.Presets) cmbDns.Items.Add(pr.Label);
            cmbDns.SelectedIndex = Math.Min(prevDns, cmbDns.Items.Count - 1);
            btnApplyDns.LabelText = I18n.T("Áp dụng", "Apply");
            btnResetDns.LabelText = I18n.T("Mặc định ISP", "Default ISP");
            btnApplyDns.Invalidate(); btnResetDns.Invalidate();

            btnTestCpu.LabelText = testingLoad ? I18n.T("Đang đo 2s...", "Testing 2s...") : I18n.T("Test tải CPU 2s", "Test CPU Load 2s");
            btnTestCpu.Invalidate();

            lblAdvPctHelp.Text = I18n.T("Giới hạn % CPU (99% = Xung gốc · 80% = Rất mát · 100% = Mở):",
                                        "CPU Max State % (99% = Base clock · 80% = Ultra cool · 100% = Unlocked):");
            btnApplyPct.LabelText = I18n.T("Áp dụng", "Apply");
            btnApplyPct.Invalidate();
            lblAdvOverlay.Text = I18n.T("Nguồn Win:", "Win Power:");
            chkDC.Text = I18n.T("Áp dụng cho cả khi dùng pin (DC)", "Apply on battery (DC) too");

            suppressEvents = true;
            int prevBoost = cmbBoost.SelectedIndex;
            cmbBoost.Items.Clear();
            cmbBoost.Items.AddRange(BoostLabels);
            if (prevBoost >= 0 && prevBoost < cmbBoost.Items.Count) cmbBoost.SelectedIndex = prevBoost;

            int prevOv = cmbOverlay.SelectedIndex;
            cmbOverlay.Items.Clear();
            cmbOverlay.Items.AddRange(OverlayLabels);
            if (prevOv >= 0 && prevOv < cmbOverlay.Items.Count) cmbOverlay.SelectedIndex = prevOv;
            suppressEvents = false;

            if (string.IsNullOrEmpty(lblStatus.Text))
                lblStatus.Text = I18n.T("Tự động nhận diện phần cứng · Nút viền sáng + ✓ là chế độ đang chạy.",
                                        "Auto hardware detection · Highlighted + ✓ tile is currently active.");
            UpdateFormLayout();
        }

        private void ApplyGpuAvailabilityUI()
        {
            bool ready = (VfCurveManager.State == GpuSupportState.Ready);
            for (int i = 0; i < 5; i++) tileGpuProfiles[i].Visible = ready;
            tileGpuSleep.Visible = ready;
            cardCustomGpu.Visible = ready;
            lnkOpenAb.Visible = !string.IsNullOrEmpty(HardwareInfo.AfterburnerExe);
            btnMeasureGpu.Visible = HardwareInfo.HasNvidiaGpu;

            if (ready)
            {
                cardGpuWarning.Visible = false;
                for (int i = 0; i < 5; i++)
                {
                    var pr = VfCurveManager.AutoPresets[i];
                    tileGpuProfiles[i].Title = pr.Name;
                    tileGpuProfiles[i].Subtitle = string.Format("{0} mV · {1} MHz", pr.TargetMv, pr.TargetMhz);
                    tileGpuProfiles[i].Invalidate();
                }

                voltagePoints = VfCurveManager.GetSelectableVoltagePoints();
                suppressEvents = true;
                cmbCustomMv.Items.Clear();
                foreach (var pt in voltagePoints)
                    cmbCustomMv.Items.Add(((int)Math.Round(pt.Mv)) + " mV");
                suppressEvents = false;
            }
            else
            {
                cardGpuWarning.Visible = true;
                cardGpuWarning.BringToFront();

                if (VfCurveManager.State == GpuSupportState.AfterburnerMissing)
                {
                    cardGpuWarning.FillColor = Color.FromArgb(40, 28, 18);
                    cardGpuWarning.BorderColor = accentAmber;
                    lblWarnTitle.Text = I18n.T("⚠ Chưa tìm thấy MSI Afterburner", "⚠ MSI Afterburner Not Found");
                    lblWarnTitle.ForeColor = accentAmber;
                    lblWarnDesc.Text = string.Format(
                        I18n.T(
                            "Đã nhận diện GPU {0}, nhưng chưa thấy MSI Afterburner trên máy.\n" +
                            "• Nếu chưa cài: bấm 'Tải Afterburner ↗' rồi cài đặt.\n" +
                            "• Nếu đã cài ở thư mục khác / Portable: bấm 'Chọn file .exe...' để chỉ tới MSIAfterburner.exe.",
                            "Detected GPU {0}, but MSI Afterburner was not found.\n" +
                            "• Not installed yet: click 'Download Afterburner ↗' to install.\n" +
                            "• Portable / custom folder: click 'Browse .exe...' to select MSIAfterburner.exe."),
                        HardwareInfo.GpuName);
                    btnWarnAction.Visible = true;
                    btnWarnAction.LabelText = I18n.T("Tải Afterburner ↗", "Download Afterburner ↗");
                    btnWarnBrowse.Visible = true;
                    btnWarnBrowse.LabelText = I18n.T("📂 Chọn file .exe...", "📂 Browse .exe...");
                    btnWarnRecheck.Visible = true;
                    btnWarnRecheck.LabelText = I18n.T("↻ Kiểm tra", "↻ Recheck");
                    btnWarnRecheck.Location = new Point(S(354), S(142));
                }
                else if (VfCurveManager.State == GpuSupportState.MissingDefaultsCurve)
                {
                    cardGpuWarning.FillColor = Color.FromArgb(40, 28, 18);
                    cardGpuWarning.BorderColor = accentAmber;
                    lblWarnTitle.Text = I18n.T("⚠ Chưa có dữ liệu đường cong VF trong Afterburner", "⚠ Stock VF Curve Not Exported Yet");
                    lblWarnTitle.ForeColor = accentAmber;
                    lblWarnDesc.Text = string.Format(
                        I18n.T(
                            "Đã thấy Afterburner tại: {0}\n" +
                            "Khởi tạo bảng VF (chỉ làm 1 lần): bấm 'Mở Afterburner ↗' → bấm Ctrl+F (Curve Editor) → kéo nhẹ 1 chấm bất kỳ → bấm Apply (✓) rồi bấm Lưu (💾) vào ô số 1 → bấm '↻ Kiểm tra'.",
                            "Found Afterburner at: {0}\n" +
                            "One-time VF init: click 'Open Afterburner ↗' → press Ctrl+F (Curve Editor) → nudge any dot slightly → click Apply (✓) & Save (💾) to Profile 1 → click '↻ Recheck'."),
                        HardwareInfo.AfterburnerDir ?? "");
                    btnWarnAction.Visible = true;
                    btnWarnAction.LabelText = I18n.T("Mở Afterburner ↗", "Open Afterburner ↗");
                    btnWarnBrowse.Visible = true;
                    btnWarnBrowse.LabelText = I18n.T("📂 Chọn file .exe...", "📂 Browse .exe...");
                    btnWarnRecheck.Visible = true;
                    btnWarnRecheck.LabelText = I18n.T("↻ Kiểm tra", "↻ Recheck");
                    btnWarnRecheck.Location = new Point(S(354), S(142));
                }
                else
                {
                    cardGpuWarning.FillColor = Color.FromArgb(24, 28, 37);
                    cardGpuWarning.BorderColor = Color.FromArgb(56, 66, 86);
                    lblWarnTitle.Text = I18n.T("ℹ Không phát hiện GPU rời NVIDIA", "ℹ No NVIDIA Discrete GPU Detected");
                    lblWarnTitle.ForeColor = accentCyan;
                    lblWarnDesc.Text = string.Format(
                        I18n.T(
                            "Máy đang dùng: {0}.\n" +
                            "Tính năng Undervolt / OC đường cong VF hiện chỉ hỗ trợ GPU NVIDIA (RTX/GTX) qua MSI Afterburner.\n" +
                            "Bạn vẫn có thể dùng đầy đủ các tính năng chỉnh CPU và Mạng/DNS ở trên & dưới.",
                            "Detected GPU: {0}.\n" +
                            "VF Curve Undervolt / OC currently supports NVIDIA GPUs (RTX/GTX) via MSI Afterburner.\n" +
                            "CPU clock tuning and Network/DNS controls remain fully available."),
                        HardwareInfo.GpuName);
                    btnWarnAction.Visible = false;
                    btnWarnBrowse.Visible = false;
                    btnWarnRecheck.Visible = true;
                    btnWarnRecheck.LabelText = I18n.T("↻ Kiểm tra", "↻ Recheck");
                    btnWarnRecheck.Location = new Point(S(18), S(142));
                }
                btnWarnAction.Invalidate(); btnWarnBrowse.Invalidate(); btnWarnRecheck.Invalidate();
                cardGpuWarning.Invalidate();
            }
        }

        private void BrowseForAfterburner()
        {
            using (var ofd = new OpenFileDialog())
            {
                ofd.Title = I18n.T("Chọn file MSIAfterburner.exe", "Select MSIAfterburner.exe");
                ofd.Filter = "MSI Afterburner (MSIAfterburner.exe)|MSIAfterburner.exe|Executable (*.exe)|*.exe";
                ofd.FileName = "MSIAfterburner.exe";
                ofd.CheckFileExists = true;
                if (ofd.ShowDialog(this) == DialogResult.OK)
                {
                    string picked = ofd.FileName;
                    if (!File.Exists(picked))
                    {
                        SetStatus(false, I18n.T("✗ File không tồn tại.", "✗ File does not exist."));
                        return;
                    }
                    HardwareInfo.SaveCustomAfterburnerPath(picked);
                    RecheckHardware();
                }
            }
        }

        private void OnWarningActionClick()
        {
            if (VfCurveManager.State == GpuSupportState.AfterburnerMissing)
            {
                try
                {
                    Process.Start(new ProcessStartInfo { FileName = AfterburnerDownloadUrl, UseShellExecute = true });
                    SetStatus(true, I18n.T("Đã mở trang tải chính chủ MSI Afterburner. Cài xong bạn bấm 'Kiểm tra'.",
                                           "Opened official MSI Afterburner download page. Click 'Recheck' after installing."));
                }
                catch (Exception ex) { SetStatus(false, I18n.T("✗ Không mở được trình duyệt: ", "✗ Failed to open browser: ") + ex.Message); }
            }
            else if (VfCurveManager.State == GpuSupportState.MissingDefaultsCurve)
            {
                OpenAfterburnerUi();
            }
        }

        private void RecheckHardware()
        {
            HardwareInfo.Detect(false);
            VfCurveManager.Reload();
            ApplyGpuAvailabilityUI();
            LoadSavedCustomInputs();
            RefreshAllStates();
            if (VfCurveManager.State == GpuSupportState.Ready)
                SetStatus(true, I18n.T("✓ Đã nhận diện MSI Afterburner & bảng VF gốc — sẵn sàng Undervolt / OC!",
                                       "✓ MSI Afterburner & stock VF curve detected — ready for GPU UV/OC!"));
            else
            {
                lblStatus.Text = "⚠ " + VfCurveManager.StateMessage;
                lblStatus.ForeColor = accentAmber;
            }
        }

        private PillButton AddQuickOffsetButton(string label, int offset, int x, int y, int w)
        {
            var btn = new PillButton
            {
                LabelText = label,
                Location = new Point(S(x), S(y)),
                Size = new Size(S(w), S(21)),
                TextColor = offset == VfCurveManager.SafeCommunityOffsetMhz ? accentGreen : textMuted,
                FontSize = 7.6f,
                Radius = S(5)
            };
            btn.Click += (s, e) =>
            {
                if (VfCurveManager.State != GpuSupportState.Ready) return;
                int mv = GetSelectedCustomMv();
                var pt = VfCurveManager.FindClosestPoint(mv);
                int target = (int)Math.Round(pt.BaseMhz) + offset;
                target = Math.Max((int)numCustomMhz.Minimum, Math.Min((int)numCustomMhz.Maximum, target));
                suppressEvents = true;
                numCustomMhz.Value = target;
                suppressEvents = false;
                lastCustomOffset = offset;
                UpdateCustomInfoLabel(false);
            };
            cardCustomGpu.Controls.Add(btn);
            return btn;
        }

        private int GetSelectedCustomMv()
        {
            if (cmbCustomMv.SelectedIndex >= 0 && cmbCustomMv.SelectedIndex < voltagePoints.Count)
                return (int)Math.Round(voltagePoints[cmbCustomMv.SelectedIndex].Mv);
            return 850;
        }

        private void SelectClosestMvInCombo(int targetMv)
        {
            if (cmbCustomMv.Items.Count == 0 || voltagePoints.Count == 0) return;
            int bestIdx = 0;
            int bestDiff = int.MaxValue;
            for (int i = 0; i < voltagePoints.Count; i++)
            {
                int v = (int)Math.Round(voltagePoints[i].Mv);
                int d = Math.Abs(v - targetMv);
                if (d < bestDiff) { bestDiff = d; bestIdx = i; }
            }
            cmbCustomMv.SelectedIndex = bestIdx;
        }

        private void OnCustomMvChanged()
        {
            if (suppressEvents || VfCurveManager.State != GpuSupportState.Ready) return;
            int mv = GetSelectedCustomMv();
            var pt = VfCurveManager.FindClosestPoint(mv);
            int suggested = (int)Math.Round(pt.BaseMhz) + lastCustomOffset;
            suggested = Math.Max((int)numCustomMhz.Minimum, Math.Min((int)numCustomMhz.Maximum, suggested));
            suppressEvents = true;
            numCustomMhz.Value = suggested;
            suppressEvents = false;
            UpdateCustomInfoLabel(false);
        }

        private void UpdateCustomInfoLabel(bool updateOffset)
        {
            if (VfCurveManager.State != GpuSupportState.Ready) return;
            int mv = GetSelectedCustomMv();
            var pt = VfCurveManager.FindClosestPoint(mv);
            int stock = (int)Math.Round(pt.BaseMhz);
            int cur = (int)numCustomMhz.Value;
            int off = cur - stock;
            if (updateOffset && !suppressEvents) lastCustomOffset = off;

            string tag;
            Color col;
            if (off <= 0)        { tag = I18n.T("Hạ xung / Mát", "Underclock / Cool"); col = accentCyan; }
            else if (off <= 165) { tag = I18n.T("An toàn", "Safe"); col = accentGreen; }
            else if (off <= 240) { tag = I18n.T("OC khá cao", "Moderate OC"); col = accentCyan; }
            else if (off <= 315) { tag = I18n.T("Cao · cần test", "High · test"); col = accentAmber; }
            else                 { tag = I18n.T("Rất cao · dễ crash!", "Very high · risky!"); col = accentRed; }

            int mem = (int)numCustomMem.Value;
            string memTxt = mem != 0 ? string.Format(" · VRAM {0:+#;-#;0}", mem) : "";
            lblCustomInfo.Text = string.Format(
                I18n.T("Gốc {0}mV: {1} MHz → {2:+#;-#;0} MHz{3} ({4})",
                       "Stock {0}mV: {1} MHz → {2:+#;-#;0} MHz{3} ({4})"),
                mv, stock, off, memTxt, tag);
            lblCustomInfo.ForeColor = col;
        }

        private void UpdateFormLayout()
        {
            if (advancedOpen)
            {
                cardAdvanced.Visible = true;
                btnAdvToggle.LabelText = I18n.T("⚙ Ẩn tinh chỉnh CPU nâng cao ▴", "⚙ Hide Advanced CPU Tuning ▴");
                btnAdvToggle.Invalidate();
                lblStatus.Location = new Point(S(20), S(858));
                ClientSize = new Size(S(BaseWidth), S(ExpandedHeight - 12));
            }
            else
            {
                cardAdvanced.Visible = false;
                btnAdvToggle.LabelText = I18n.T("⚙ Tinh chỉnh CPU nâng cao ▾", "⚙ Advanced CPU Tuning ▾");
                btnAdvToggle.Invalidate();
                lblStatus.Location = new Point(S(20), S(676));
                ClientSize = new Size(S(BaseWidth), S(CompactHeight - 4));
            }
        }

        private void ToggleAdvanced()
        {
            advancedOpen = !advancedOpen;
            UpdateFormLayout();
            ActiveControl = dummyFocus;
        }

        private void SetStatus(bool ok, string msg)
        {
            lblStatus.Text = msg;
            lblStatus.ForeColor = ok ? accentGreen : accentRed;
        }

        private bool IsAfterburnerRunning()
        {
            return Process.GetProcessesByName("MSIAfterburner").Length > 0;
        }

        private int ReadRegInt(string name, int fallback)
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(RegPath))
                {
                    if (k != null)
                    {
                        object v = k.GetValue(name);
                        if (v != null) return Convert.ToInt32(v);
                    }
                }
            }
            catch { }
            return fallback;
        }

        private void WriteRegInt(string name, int val)
        {
            try
            {
                using (var k = Registry.CurrentUser.CreateSubKey(RegPath))
                {
                    if (k != null) k.SetValue(name, val);
                }
            }
            catch { }
        }

        private void LoadSavedCustomInputs()
        {
            if (VfCurveManager.State != GpuSupportState.Ready || VfCurveManager.AutoPresets.Length < 3) return;
            var defP3 = VfCurveManager.AutoPresets[2];
            int mv  = ReadRegInt("CustomMV", defP3.TargetMv);
            int mhz = ReadRegInt("CustomMHz", defP3.TargetMhz);
            int mem = ReadRegInt("CustomMem", 0);
            suppressEvents = true;
            SelectClosestMvInCombo(mv);
            numCustomMhz.Value = Math.Max((int)numCustomMhz.Minimum, Math.Min((int)numCustomMhz.Maximum, mhz));
            numCustomMem.Value = Math.Max((int)numCustomMem.Minimum, Math.Min((int)numCustomMem.Maximum, mem));
            suppressEvents = false;
            var pt = VfCurveManager.FindClosestPoint(GetSelectedCustomMv());
            lastCustomOffset = (int)numCustomMhz.Value - (int)Math.Round(pt.BaseMhz);
            UpdateCustomInfoLabel(false);
        }

        private void RefreshAllStates()
        {
            // 1. CPU state
            uint thAc, thDc, bAc, bDc;
            NativePower.ReadValue(NativePower.PROCTHROTTLEMAX1, out thAc, out thDc);
            if (thAc == 0) NativePower.ReadValue(NativePower.PROCTHROTTLEMAX, out thAc, out thDc);
            NativePower.ReadValue(NativePower.PERFBOOSTMODE, out bAc, out bDc);
            Guid ov = NativePower.GetOverlay();

            string ovShort = ov == NativePower.OVERLAY_EFFICIENCY ? I18n.T("Tiết kiệm", "Efficiency")
                           : ov == NativePower.OVERLAY_PERFORMANCE ? I18n.T("Hiệu năng", "Performance") : I18n.T("Cân bằng", "Balanced");
            lblCpuDetail.Text = string.Format("{0}%  ·  Boost {1}  ·  {2}", thAc, bAc, ovShort);

            bool isCpuOffice   = (thAc <= 85 && bAc == 0);
            bool isCpuGame     = (!isCpuOffice && (bAc == 0 || thAc == 99));
            bool isCpuBalanced = (thAc == 100 && bAc != 0 && ov == NativePower.OVERLAY_EFFICIENCY);
            bool isCpuFull     = (thAc == 100 && bAc == 2 && ov == NativePower.OVERLAY_PERFORMANCE);

            tileCpuOffice.IsActive   = isCpuOffice;
            tileCpuGame.IsActive     = isCpuGame;
            tileCpuBalanced.IsActive = isCpuBalanced;
            tileCpuFull.IsActive     = isCpuFull;

            suppressEvents = true;
            if (thAc >= sliderPct.Minimum && thAc <= sliderPct.Maximum)
            {
                sliderPct.Value = (int)thAc;
                lblSliderVal.Text = thAc + "%";
            }
            if (bAc < BoostLabels.Length) cmbBoost.SelectedIndex = (int)bAc;
            cmbOverlay.SelectedIndex = ov == NativePower.OVERLAY_EFFICIENCY ? 0
                                     : ov == NativePower.OVERLAY_PERFORMANCE ? 2 : 1;
            suppressEvents = false;

            // 2. GPU / Afterburner state
            bool abRun = IsAfterburnerRunning();
            int lastP = ReadRegInt("LastProfileNum", 0);
            bool isCustom = (ReadRegInt("IsCustomActive", 0) == 1);

            if (VfCurveManager.State == GpuSupportState.Ready)
            {
                for (int i = 0; i < 5; i++)
                    tileGpuProfiles[i].IsActive = (abRun && !isCustom && lastP == (i + 1));
                tileGpuSleep.IsActive = (!abRun);

                cardCustomGpu.BorderColor = (abRun && isCustom) ? accentPurple : Color.FromArgb(42, 49, 64);
                cardCustomGpu.Invalidate();

                if (abRun)
                {
                    if (isCustom)
                    {
                        int cmv  = ReadRegInt("CustomMV", 850);
                        int cmhz = ReadRegInt("CustomMHz", 2200);
                        int cmem = ReadRegInt("CustomMem", 0);
                        string mStr = cmem != 0 ? string.Format(" {0:+#;-#;0}M", cmem) : "";
                        lblGpuBadge.Text = string.Format("● Custom {0}mV · {1}{2}", cmv, cmhz, mStr);
                        lblGpuBadge.ForeColor = accentPurple;
                    }
                    else if (lastP >= 1 && lastP <= 5 && VfCurveManager.AutoPresets.Length >= lastP)
                    {
                        var pr = VfCurveManager.AutoPresets[lastP - 1];
                        lblGpuBadge.Text = string.Format("● {0} ({1} mV)", pr.Name, pr.TargetMv);
                        lblGpuBadge.ForeColor = (lastP == 5) ? accentPurple : accentGreen;
                    }
                    else
                    {
                        lblGpuBadge.Text = I18n.T("● Afterburner đang chạy", "● Afterburner running");
                        lblGpuBadge.ForeColor = accentGreen;
                    }
                }
                else
                {
                    lblGpuBadge.Text = I18n.T("● Đang ngủ (Office)", "● Sleeping (Office)");
                    lblGpuBadge.ForeColor = accentAmber;
                }
            }
            else if (VfCurveManager.State == GpuSupportState.AfterburnerMissing)
            {
                lblGpuBadge.Text = I18n.T("⚠ Thiếu Afterburner", "⚠ Missing Afterburner");
                lblGpuBadge.ForeColor = accentAmber;
                lblGpuDetail.Text = I18n.T("Cài Afterburner để UV/OC GPU", "Install Afterburner for GPU UV/OC");
            }
            else if (VfCurveManager.State == GpuSupportState.MissingDefaultsCurve)
            {
                lblGpuBadge.Text = I18n.T("⚠ Chưa có bảng VF gốc", "⚠ Missing VF Curve");
                lblGpuBadge.ForeColor = accentAmber;
                lblGpuDetail.Text = I18n.T("Mở Afterburner → Ctrl+F → Lưu ô 1", "Open Afterburner → Ctrl+F → Save #1");
            }
            else
            {
                lblGpuBadge.Text = I18n.T("● Không có GPU NVIDIA", "● No NVIDIA GPU");
                lblGpuBadge.ForeColor = textMuted;
                lblGpuDetail.Text = HardwareInfo.GpuName;
            }

            // 3. Combo highlights
            tileComboGame.IsActive    = (isCpuGame && VfCurveManager.State == GpuSupportState.Ready && abRun && !isCustom && lastP == 3);
            tileComboOffice.IsActive  = (isCpuOffice && !abRun);
            tileComboDefault.IsActive = (isCpuFull && !abRun);

            // 4. DNS state
            if (!dnsBusy)
            {
                var dns = DnsHelper.Inspect();
                lblDnsBadge.Text = dns.BadgeText;
                if (dns.IsCustomDnsActive)
                {
                    lblDnsBadge.ForeColor = accentGreen;
                    cardDns.BorderColor = accentCyan;
                    if (!dnsComboInitialized && dns.MatchedPresetIndex >= 0 && dns.MatchedPresetIndex < cmbDns.Items.Count)
                        cmbDns.SelectedIndex = dns.MatchedPresetIndex;
                }
                else
                {
                    lblDnsBadge.ForeColor = dns.ActiveNames.Count > 0 ? accentAmber : textMuted;
                    cardDns.BorderColor = Color.FromArgb(42, 49, 64);
                }
                dnsComboInitialized = true;
                cardDns.Invalidate();
            }
        }

        private void ApplyCpuPreset(uint pct, uint boost, Guid overlay, bool silent)
        {
            NativePower.WriteThrottleMax(pct, chkDC.Checked);
            NativePower.WriteBoostMode(boost, chkDC.Checked);
            NativePower.SetOverlay(overlay);
            if (!silent) RefreshAllStates();
        }

        private void ApplyGpuAutoProfile(int num, bool silent, string customSuccessMsg)
        {
            if (gpuBusy || VfCurveManager.State != GpuSupportState.Ready) return;
            gpuBusy = true;
            lblStatus.Text = string.Format(I18n.T("Đang nạp GPU Profile {0}...", "Applying GPU Profile {0}..."), num);
            lblStatus.ForeColor = accentCyan;

            bool needsRewrite = (ReadRegInt("PresetSchemaVersion", 0) != PresetSchemaVersion) ||
                                (ReadRegInt("IsCustomActive", 0) == 1);

            ThreadPool.QueueUserWorkItem(_ =>
            {
                string err = null;
                try
                {
                    if (needsRewrite)
                    {
                        if (!VfCurveManager.WriteAllFiveAutoProfiles(out err))
                            throw new Exception(err);
                        WriteRegInt("PresetSchemaVersion", PresetSchemaVersion);
                    }

                    bool running = IsAfterburnerRunning();
                    string args = running
                        ? string.Format("-Profile{0}", num)
                        : string.Format("-m -Profile{0}", num);

                    Process.Start(new ProcessStartInfo
                    {
                        FileName = HardwareInfo.AfterburnerExe,
                        Arguments = args,
                        UseShellExecute = false
                    });
                    WriteRegInt("LastProfileNum", num);
                    WriteRegInt("IsCustomActive", 0);
                    Thread.Sleep(700);
                }
                catch (Exception ex) { err = ex.Message; }

                try
                {
                    BeginInvoke((Action)(() =>
                    {
                        gpuBusy = false;
                        RefreshAllStates();
                        if (err != null)
                        {
                            SetStatus(false, I18n.T("✗ Lỗi nạp GPU Profile: ", "✗ Failed to apply GPU Profile: ") + err);
                        }
                        else if (!string.IsNullOrEmpty(customSuccessMsg))
                        {
                            SetStatus(true, customSuccessMsg);
                        }
                        else if (!silent)
                        {
                            var pr = VfCurveManager.AutoPresets[num - 1];
                            SetStatus(true, string.Format(
                                I18n.T("✓ Đã bật {0} ({1} mV · {2} MHz) — Afterburner thu nhỏ dưới khay.",
                                       "✓ Applied {0} ({1} mV · {2} MHz) — Afterburner minimized to tray."),
                                pr.Name, pr.TargetMv, pr.TargetMhz));
                        }
                    }));
                }
                catch { }
            });
        }

        private void ApplyCustomGpuCurve()
        {
            if (gpuBusy || VfCurveManager.State != GpuSupportState.Ready) return;
            int mv  = GetSelectedCustomMv();
            int mhz = (int)numCustomMhz.Value;
            int mem = (int)numCustomMem.Value;

            gpuBusy = true;
            btnApplyCustom.Enabled = false;
            lblStatus.Text = string.Format(I18n.T("Đang dựng đường cong tùy chỉnh {0} mV · {1} MHz...", "Building custom curve {0} mV · {1} MHz..."), mv, mhz);
            lblStatus.ForeColor = accentPurple;

            ThreadPool.QueueUserWorkItem(_ =>
            {
                string err = null;
                int actualMv = mv, stockMhz = mhz, offMhz = 0;
                try
                {
                    if (!VfCurveManager.WriteCustomToSlot5(mv, mhz, mem, out actualMv, out stockMhz, out offMhz, out err))
                        throw new Exception(err);

                    Process.Start(new ProcessStartInfo
                    {
                        FileName = HardwareInfo.AfterburnerExe,
                        Arguments = "-m -Profile5",
                        UseShellExecute = false
                    });
                    WriteRegInt("CustomMV", actualMv);
                    WriteRegInt("CustomMHz", mhz);
                    WriteRegInt("CustomMem", mem);
                    WriteRegInt("LastProfileNum", 5);
                    WriteRegInt("IsCustomActive", 1);
                    Thread.Sleep(800);
                }
                catch (Exception ex) { err = ex.Message; }

                try
                {
                    BeginInvoke((Action)(() =>
                    {
                        gpuBusy = false;
                        btnApplyCustom.Enabled = true;
                        RefreshAllStates();
                        if (err != null)
                        {
                            SetStatus(false, I18n.T("✗ Lỗi áp dụng chỉnh tay: ", "✗ Failed to apply custom curve: ") + err);
                        }
                        else
                        {
                            string mTxt = mem != 0 ? string.Format(" · VRAM {0:+#;-#;0}", mem) : "";
                            lblStatus.Text = string.Format(
                                I18n.T("✓ Đã ép tùy chỉnh: {0} mV · {1} MHz ({2:+#;-#;0} MHz){3}.",
                                       "✓ Custom curve applied: {0} mV · {1} MHz ({2:+#;-#;0} MHz){3}."),
                                actualMv, mhz, offMhz, mTxt);
                            lblStatus.ForeColor = accentPurple;
                        }
                    }));
                }
                catch { }
            });
        }

        private void CloseAfterburner(bool silent)
        {
            try
            {
                VfCurveManager.StopAfterburnerAndWait();
                if (!silent)
                {
                    RefreshAllStates();
                    lblStatus.Text = I18n.T("✓ Đã tắt hẳn MSI Afterburner — GPU sẽ tự ngủ khi làm việc nhẹ.",
                                            "✓ Closed MSI Afterburner — discrete GPU can sleep during light work.");
                    lblStatus.ForeColor = accentAmber;
                }
            }
            catch (Exception ex)
            {
                if (!silent) SetStatus(false, I18n.T("✗ Lỗi đóng Afterburner: ", "✗ Failed to close Afterburner: ") + ex.Message);
            }
        }

        private void OpenAfterburnerUi()
        {
            if (string.IsNullOrEmpty(HardwareInfo.AfterburnerExe) || !File.Exists(HardwareInfo.AfterburnerExe)) return;
            try
            {
                // Wake NVIDIA dGPU first on Optimus laptops so Afterburner detects the real VEN_10DE GPU
                if (HardwareInfo.HasNvidiaGpu)
                {
                    try
                    {
                        var wake = Process.Start(new ProcessStartInfo
                        {
                            FileName = "nvidia-smi",
                            Arguments = "--query-gpu=name --format=csv,noheader",
                            UseShellExecute = false,
                            CreateNoWindow = true
                        });
                        if (wake != null) wake.WaitForExit(1500);
                    }
                    catch { }
                }
                Process.Start(new ProcessStartInfo { FileName = HardwareInfo.AfterburnerExe, UseShellExecute = false });
                lblStatus.Text = I18n.T("Đã mở MSI Afterburner (bấm Ctrl+F → kéo nhẹ 1 chấm → Apply ✓ → Lưu 💾 ô số 1).",
                                        "Opened MSI Afterburner (press Ctrl+F → nudge 1 dot → Apply ✓ → Save 💾 to #1).");
                lblStatus.ForeColor = accentCyan;
            }
            catch { }
        }

        private void ApplyDnsMode(bool resetToIsp)
        {
            if (dnsBusy) return;
            int idx = Math.Max(0, cmbDns.SelectedIndex);
            var preset = DnsHelper.Presets[idx];
            dnsBusy = true;
            btnApplyDns.Enabled = false;
            btnResetDns.Enabled = false;
            lblDnsBadge.Text = I18n.T("● Đang áp dụng...", "● Applying...");
            lblDnsBadge.ForeColor = accentCyan;
            lblStatus.Text = resetToIsp
                ? I18n.T("Đang trả DNS về Mặc định (DHCP) cho Wi-Fi, LAN & USB...", "Resetting DNS to Default (DHCP) for Wi-Fi, LAN & USB...")
                : string.Format(I18n.T("Đang bật DNS {0} ({1}) cho Wi-Fi, LAN & USB...", "Applying {0} DNS ({1}) to Wi-Fi, LAN & USB..."), preset.ShortName, preset.V4Primary);
            lblStatus.ForeColor = accentCyan;

            ThreadPool.QueueUserWorkItem(_ =>
            {
                List<string> updated = null;
                string err = null;
                try
                {
                    updated = resetToIsp ? DnsHelper.ResetDnsToAutoAll() : DnsHelper.ApplyPresetToAll(idx);
                }
                catch (Exception ex) { err = ex.Message; }

                try
                {
                    BeginInvoke((Action)(() =>
                    {
                        dnsBusy = false;
                        btnApplyDns.Enabled = true;
                        btnResetDns.Enabled = true;
                        RefreshAllStates();
                        if (err != null)
                        {
                            SetStatus(false, I18n.T("✗ Lỗi đổi DNS: ", "✗ DNS update failed: ") + err);
                        }
                        else if (updated == null || updated.Count == 0)
                        {
                            SetStatus(false, I18n.T("✗ Không tìm thấy card mạng (Wi-Fi / LAN / USB).", "✗ No target network adapters found."));
                        }
                        else
                        {
                            string list = string.Join(", ", updated.ToArray());
                            if (!resetToIsp)
                            {
                                string tag = HardwareInfo.IsWindows11 ? " + DoH" : "";
                                SetStatus(true, string.Format(
                                    I18n.T("✓ Đã bật DNS {0} ({1}{2}) cho: {3}.", "✓ Applied {0} DNS ({1}{2}) to: {3}."),
                                    preset.ShortName, preset.V4Primary, tag, list));
                            }
                            else
                            {
                                lblStatus.Text = I18n.T("✓ Đã trả DNS Mặc định (ISP) cho: ", "✓ Reset DNS to Default (ISP) for: ") + list + ".";
                                lblStatus.ForeColor = accentAmber;
                            }
                        }
                    }));
                }
                catch { }
            });
        }

        private void RunQuickLoadTest()
        {
            if (testingLoad) return;
            testingLoad = true;
            btnTestCpu.Enabled = false;
            btnTestCpu.LabelText = I18n.T("Đang đo 2s...", "Testing 2s...");
            btnTestCpu.Invalidate();
            lblStatus.Text = I18n.T("Đang kéo tải nhẹ 6 luồng trong 2 giây để đo xung đỉnh CPU...",
                                    "Running a light 6-thread load for 2 seconds to measure peak CPU clock...");
            lblStatus.ForeColor = accentCyan;

            ThreadPool.QueueUserWorkItem(_ =>
            {
                var sw = Stopwatch.StartNew();
                var threads = new Thread[6];
                for (int i = 0; i < threads.Length; i++)
                {
                    threads[i] = new Thread(() =>
                    {
                        double x = 1.0;
                        while (sw.ElapsedMilliseconds < 2000) x = Math.Sqrt(x + 1.23456);
                    }) { IsBackground = true };
                    threads[i].Start();
                }

                double peak = 0;
                for (int k = 0; k < 4; k++)
                {
                    Thread.Sleep(450);
                    try
                    {
                        if (perfCounter != null)
                        {
                            double g = (HardwareInfo.CpuBaseMhz * (perfCounter.NextValue() / 100.0)) / 1000.0;
                            if (g > peak) peak = g;
                        }
                    }
                    catch { }
                }
                foreach (var t in threads) t.Join();

                try
                {
                    BeginInvoke((Action)(() =>
                    {
                        testingLoad = false;
                        btnTestCpu.Enabled = true;
                        btnTestCpu.LabelText = I18n.T("Test tải CPU 2s", "Test CPU Load 2s");
                        btnTestCpu.Invalidate();
                        SetStatus(true, string.Format(
                            I18n.T("✓ Xung CPU thực tế dưới tải 2s đạt đỉnh ~{0:0.00} GHz.",
                                   "✓ Peak CPU clock under 2s load: ~{0:0.00} GHz."), peak));
                    }));
                }
                catch { }
            });
        }

        private void CheckGpuOnce()
        {
            if (checkingGpu || !HardwareInfo.HasNvidiaGpu) return;
            checkingGpu = true;
            btnMeasureGpu.Enabled = false;
            lblGpuDetail.Text = I18n.T("Đang đo GPU...", "Reading GPU...");
            lblGpuDetail.ForeColor = accentCyan;

            ThreadPool.QueueUserWorkItem(_ =>
            {
                string result = "Không đọc được GPU (cần driver NVIDIA).";
                try
                {
                    var psi = new ProcessStartInfo
                    {
                        FileName = "nvidia-smi",
                        Arguments = "--query-gpu=temperature.gpu,power.draw,clocks.gr --format=csv,noheader",
                        RedirectStandardOutput = true,
                        UseShellExecute = false,
                        CreateNoWindow = true
                    };
                    using (var p = Process.Start(psi))
                    {
                        string outText = p.StandardOutput.ReadToEnd().Trim();
                        p.WaitForExit(4000);
                        if (!string.IsNullOrEmpty(outText))
                        {
                            string[] parts = outText.Split(',');
                            if (parts.Length >= 3)
                                result = string.Format("{0}°C  ·  {1}  ·  {2}", parts[0].Trim(), parts[2].Trim(), parts[1].Trim());
                            else result = outText;
                        }
                    }
                }
                catch { }

                try
                {
                    BeginInvoke((Action)(() =>
                    {
                        checkingGpu = false;
                        btnMeasureGpu.Enabled = true;
                        lblGpuDetail.Text = result;
                        lblGpuDetail.ForeColor = textWhite;
                    }));
                }
                catch { }
            });
        }

        private void LiveTimer_Tick(object sender, EventArgs e)
        {
            try
            {
                if (perfCounter != null && utilCounter != null)
                {
                    float perfPct = perfCounter.NextValue();
                    float utilPct = utilCounter.NextValue();
                    double liveGHz = (HardwareInfo.CpuBaseMhz * (perfPct / 100.0)) / 1000.0;
                    if (liveGHz > 0.2) lblCpuGHz.Text = string.Format("{0:0.00} GHz", liveGHz);
                    int load = Math.Min(100, Math.Max(0, (int)Math.Round(utilPct)));
                    lblCpuLoad.Text = load + "%";
                }
                tickCount++;
                if (tickCount % 3 == 0) RefreshAllStates();
            }
            catch { }
        }
    }

    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            bool simNoAb = false;
            if (args != null && args.Length > 0)
            {
                for (int i = 0; i < args.Length; i++)
                {
                    if (string.Equals(args[i], "--sim-no-ab", StringComparison.OrdinalIgnoreCase))
                        simNoAb = true;
                }
                if (string.Equals(args[0], "--diag", StringComparison.OrdinalIgnoreCase))
                {
                    HardwareInfo.Detect(simNoAb);
                    VfCurveManager.Reload();
                    var sb = new StringBuilder();
                    sb.AppendLine("OS: " + (HardwareInfo.IsWindows11 ? "Windows 11 (DoH supported)" : "Windows 10"));
                    sb.AppendLine("CPU: " + HardwareInfo.CpuName + " (Base " + HardwareInfo.CpuBaseMhz + " MHz)");
                    sb.AppendLine("GPU: " + HardwareInfo.GpuName + " (NVIDIA=" + HardwareInfo.HasNvidiaGpu + ")");
                    sb.AppendLine("Afterburner: " + (HardwareInfo.AfterburnerExe ?? "<NOT FOUND>"));
                    sb.AppendLine("GPU Support State: " + VfCurveManager.State + " — " + VfCurveManager.StateMessage);
                    if (VfCurveManager.AutoPresets != null && VfCurveManager.AutoPresets.Length > 0)
                    {
                        sb.AppendLine("Auto-Generated 5 Profiles (+120 MHz safe offset):");
                        foreach (var pr in VfCurveManager.AutoPresets)
                            sb.AppendLine(string.Format("  {0}: {1} mV -> {2} MHz (Mem {3:+#;-#;0})", pr.Name, pr.TargetMv, pr.TargetMhz, pr.MemOffsetMhz));
                    }
                    var dns = DnsHelper.Inspect();
                    sb.AppendLine("Network DNS: " + dns.BadgeText);
                    File.WriteAllText(Path.Combine(Path.GetTempPath(), "wintuner_diag.log"), sb.ToString(), Encoding.UTF8);
                    return 0;
                }
            }

            NativePower.SetProcessDPIAware();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm(simNoAb));
            return 0;
        }
    }
}
