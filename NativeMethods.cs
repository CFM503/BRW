using System;
using System.Diagnostics;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;

namespace EBSBrowser
{
    internal static class NativeMethods
    {
        public const int INTERNET_OPTION_END_BROWSER_SESSION = 42;
        public const int OLECMDID_OPTICAL_ZOOM = 63;
        public const int OLECMDEXECOPT_DONTPROMPTUSER = 2;

        public const uint ES_SYSTEM_REQUIRED = 0x00000001;
        public const uint ES_DISPLAY_REQUIRED = 0x00000002;
        public const uint ES_CONTINUOUS = 0x80000000;

        public const int INTERNET_COOKIE_HTTPONLY = 0x00002000;

        private const byte VK_SHIFT = 0x10;
        private const uint KEYEVENTF_KEYUP = 0x0002;
        private const uint WM_KEYDOWN = 0x0100;
        private const uint WM_KEYUP = 0x0101;
        private const uint WM_MOUSEMOVE = 0x0200;

        [DllImport("wininet.dll", SetLastError = true, CharSet = CharSet.Auto)]
        public static extern bool InternetGetCookieEx(
            string url,
            string cookieName,
            StringBuilder cookieData,
            ref int size,
            int flags,
            IntPtr pReserved);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool PostMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern IntPtr SendMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

        [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        public static extern uint SetThreadExecutionState(uint esFlags);

        [DllImport("user32.dll")]
        public static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, int dwExtraInfo);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);
        public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool EnumChildWindows(IntPtr hWndParent, EnumWindowsProc lpEnumFunc, IntPtr lParam);

        [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        public static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

        [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        public static extern int GetClassName(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("user32.dll")]
        public static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("wininet.dll", SetLastError = true)]
        public static extern bool InternetSetOption(IntPtr hInternet, int dwOption, IntPtr lpBuffer, int dwBufferLength);

        [DllImport("user32.dll")]
        public static extern bool SetProcessDPIAware();

        [DllImport("shcore.dll")]
        public static extern int SetProcessDpiAwareness(int awareness);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool SetProcessDEPPolicy(uint dwFlags);

        public static void DisableDEP()
        {
            try
            {
                // Disables hardware Data Execution Prevention (DEP) for this 32-bit process,
                // allowing Java 6 JIT code generation and native thunks to run without OS faults.
                SetProcessDEPPolicy(0);
            }
            catch
            {
            }
        }

        public static void PreventSleep()
        {
            try
            {
                // Keep system running and display on to prevent network sleep
                SetThreadExecutionState(ES_CONTINUOUS | ES_SYSTEM_REQUIRED | ES_DISPLAY_REQUIRED);
            }
            catch
            {
            }
        }

        public static void RestoreSleep()
        {
            try
            {
                SetThreadExecutionState(ES_CONTINUOUS);
            }
            catch
            {
            }
        }

        public static void ClearSession()
        {
            try
            {
                InternetSetOption(IntPtr.Zero, INTERNET_OPTION_END_BROWSER_SESSION, IntPtr.Zero, 0);
            }
            catch
            {
            }
        }

        /// <summary>
        /// Checks whether a running process is a 32-bit Java 6 / Plug-in runtime (jp2launcher or jre6 java/javaw),
        /// avoiding unrelated 64-bit JDK / IDE Java processes on developer machines.
        /// </summary>
        public static bool IsJre6Process(Process p, string processName)
        {
            if (p == null) return false;
            if (string.Equals(processName, "jp2launcher", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            try
            {
                // Note: EBSBrowser is 32-bit x86; querying MainModule on a 64-bit java.exe throws Win32Exception (299),
                // which safely excludes 64-bit JDK processes while matching 32-bit JRE 6 processes.
                ProcessModule mod = p.MainModule;
                string file = mod != null ? mod.FileName : null;
                if (string.IsNullOrEmpty(file)) return false;
                return file.IndexOf(@"\jre6\", StringComparison.OrdinalIgnoreCase) >= 0 ||
                       file.IndexOf("1.6.0", StringComparison.OrdinalIgnoreCase) >= 0 ||
                       file.IndexOf("jre1.6", StringComparison.OrdinalIgnoreCase) >= 0;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// Returns PIDs of active JRE 6 / Java Plug-in processes hosting Oracle Forms applets.
        /// </summary>
        public static System.Collections.Generic.HashSet<uint> GetJre6Pids()
        {
            System.Collections.Generic.HashSet<uint> pids = new System.Collections.Generic.HashSet<uint>();
            foreach (string name in new string[] { "jp2launcher", "java", "javaw" })
            {
                try
                {
                    foreach (Process p in Process.GetProcessesByName(name))
                    {
                        using (p)
                        {
                            if (IsJre6Process(p, name))
                            {
                                pids.Add((uint)p.Id);
                            }
                        }
                    }
                }
                catch
                {
                }
            }
            return pids;
        }

        public static void CleanZombieJavaProcesses(bool skipIfOtherBrowserRunning = false)
        {
            try
            {
                if (skipIfOtherBrowserRunning)
                {
                    string selfName = Process.GetCurrentProcess().ProcessName;
                    Process[] siblings = Process.GetProcessesByName(selfName);
                    int count = siblings.Length;
                    foreach (Process s in siblings) s.Dispose();
                    if (count > 1)
                    {
                        Log("Startup", "Detected another EBSBrowser instance running; skipping Java cleanup.");
                        return;
                    }
                }

                string[] processNames = new string[] { "jp2launcher", "java", "javaw" };
                foreach (string name in processNames)
                {
                    Process[] procs = Process.GetProcessesByName(name);
                    foreach (Process p in procs)
                    {
                        using (p)
                        {
                            try
                            {
                                if (IsJre6Process(p, name))
                                {
                                    p.Kill();
                                }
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
        }

        /// <summary>
        /// Reads ALL cookies (including HttpOnly session cookies) for a URL from the shared WinINet cookie jar.
        /// Retries with a larger buffer so long cookie strings are never silently dropped
        /// (the old fixed 4096-char buffer made pings go out anonymously).
        /// </summary>
        public static string GetCookies(string url)
        {
            try
            {
                int size = 8192;
                for (int attempt = 0; attempt < 4; attempt++)
                {
                    StringBuilder sb = new StringBuilder(size);
                    int req = size;
                    if (InternetGetCookieEx(url, null, sb, ref req, INTERNET_COOKIE_HTTPONLY, IntPtr.Zero))
                    {
                        return sb.ToString();
                    }
                    int err = Marshal.GetLastWin32Error();
                    if (err != 122 /* ERROR_INSUFFICIENT_BUFFER */) break;
                    size = Math.Max(req + 256, size * 2);
                }
            }
            catch
            {
            }
            return "";
        }

        /// <summary>
        /// Returns only the cookie NAMES of a cookie header (values are never logged).
        /// </summary>
        public static string CookieNames(string cookieHeader)
        {
            if (string.IsNullOrEmpty(cookieHeader)) return "(none)";
            StringBuilder sb = new StringBuilder();
            foreach (string part in cookieHeader.Split(';'))
            {
                string p = part.Trim();
                int eq = p.IndexOf('=');
                string name = eq > 0 ? p.Substring(0, eq) : p;
                if (name.Length == 0) continue;
                if (sb.Length > 0) sb.Append(',');
                sb.Append(name);
            }
            return sb.ToString();
        }

        #region Foreground / input helpers (used by SessionGuard rescue)

        [StructLayout(LayoutKind.Sequential)]
        public struct RECT { public int Left, Top, Right, Bottom; }

        [DllImport("user32.dll")]
        public static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        public static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);

        [DllImport("kernel32.dll")]
        public static extern uint GetCurrentThreadId();

        [DllImport("user32.dll")]
        public static extern bool BringWindowToTop(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll")]
        public static extern bool IsIconic(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);

        [DllImport("user32.dll")]
        public static extern IntPtr GetAncestor(IntPtr hWnd, uint gaFlags);

        [DllImport("user32.dll")]
        public static extern IntPtr SetFocus(IntPtr hWnd);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr OpenInputDesktop(uint dwFlags, bool fInherit, uint dwDesiredAccess);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool CloseDesktop(IntPtr hDesktop);

        [StructLayout(LayoutKind.Sequential)]
        private struct LASTINPUTINFO
        {
            public uint cbSize;
            public uint dwTime;
        }

        [DllImport("user32.dll")]
        private static extern bool GetLastInputInfo(ref LASTINPUTINFO plii);

        /// <summary>
        /// Returns seconds elapsed since the last keyboard or mouse input across the session.
        /// Uses unchecked 32-bit subtraction to handle 49.7-day TickCount wraparound safely.
        /// </summary>
        public static double GetUserIdleSeconds()
        {
            try
            {
                LASTINPUTINFO lii = new LASTINPUTINFO();
                lii.cbSize = (uint)Marshal.SizeOf(typeof(LASTINPUTINFO));
                if (GetLastInputInfo(ref lii))
                {
                    uint elapsedMs = unchecked((uint)Environment.TickCount - lii.dwTime);
                    return elapsedMs / 1000.0;
                }
            }
            catch
            {
            }
            return 0;
        }

        private const byte VK_RETURN = 0x0D;
        private const uint DESKTOP_SWITCHDESKTOP = 0x0100;
        private const int SW_RESTORE = 9;
        private const uint GA_ROOT = 2;

        /// <summary>
        /// True when the interactive desktop is locked / on the secure desktop (UAC, Ctrl+Alt+Del).
        /// In that state no synthetic input can reach any application.
        /// </summary>
        public static bool IsDesktopLocked()
        {
            try
            {
                IntPtr hDesk = OpenInputDesktop(0, false, DESKTOP_SWITCHDESKTOP);
                if (hDesk == IntPtr.Zero) return true;
                CloseDesktop(hDesk);
                return false;
            }
            catch
            {
                return false;
            }
        }

        public static string DescribeWindow(IntPtr hWnd)
        {
            StringBuilder t = new StringBuilder(256);
            GetWindowText(hWnd, t, 256);
            StringBuilder c = new StringBuilder(256);
            GetClassName(hWnd, c, 256);
            RECT r;
            GetWindowRect(hWnd, out r);
            return string.Format("hWnd=0x{0:X} class='{1}' title='{2}' rect=({3},{4},{5}x{6}) visible={7}",
                hWnd.ToInt64(), c, t, r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top, IsWindowVisible(hWnd));
        }

        /// <summary>
        /// Reliably brings a (possibly cross-process, possibly child) window to the foreground
        /// using AttachThreadInput, which bypasses the foreground lock when the user is away.
        /// Returns true only if the window's root actually became the foreground window.
        /// </summary>
        public static bool ForceForeground(IntPtr hWnd)
        {
            try
            {
                IntPtr root = GetAncestor(hWnd, GA_ROOT);
                if (root == IntPtr.Zero) root = hWnd;
                if (IsIconic(root)) ShowWindow(root, SW_RESTORE);

                uint dummy;
                uint myThread = GetCurrentThreadId();
                IntPtr fg = GetForegroundWindow();
                uint fgThread = fg != IntPtr.Zero ? GetWindowThreadProcessId(fg, out dummy) : 0;
                uint targetThread = GetWindowThreadProcessId(hWnd, out dummy);

                bool attachedFg = fgThread != 0 && fgThread != myThread && AttachThreadInput(myThread, fgThread, true);
                bool attachedTarget = targetThread != 0 && targetThread != myThread && targetThread != fgThread &&
                                      AttachThreadInput(myThread, targetThread, true);
                try
                {
                    BringWindowToTop(root);
                    SetForegroundWindow(root);
                    if (hWnd != root) SetFocus(hWnd);
                }
                finally
                {
                    if (attachedTarget) AttachThreadInput(myThread, targetThread, false);
                    if (attachedFg) AttachThreadInput(myThread, fgThread, false);
                }

                return GetForegroundWindow() == root;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// Presses Enter through the real input queue (SendInput path), which Java AWT honours
        /// (unlike PostMessage(WM_KEYDOWN) to a Java top-level window, which AWT ignores).
        /// Caller MUST verify the foreground window first.
        /// </summary>
        public static void PressEnter()
        {
            keybd_event(VK_RETURN, 0x1C, 0, 0);
            System.Threading.Thread.Sleep(40);
            keybd_event(VK_RETURN, 0x1C, KEYEVENTF_KEYUP, 0);
        }

        #endregion

        /// <summary>
        /// Tier 2: Real Forms activity pulse down to SunAwtCanvas and SunAwtFrame message pump.
        /// Restricted strictly to JRE 6 SunAwtFrame windows while the user is idle and no modal SunAwtDialog is active.
        /// </summary>
        public static int PulseFormsActivity()
        {
            int pulsedCount = 0;
            try
            {
                // Do not inject synthetic mouse/key messages while the user is actively moving/typing
                double idleSec = GetUserIdleSeconds();
                if (idleSec < 15.0) return 0;

                System.Collections.Generic.HashSet<uint> jrePids = GetJre6Pids();
                if (jrePids.Count == 0) return 0;

                // Skip any Java PID that currently displays a visible modal SunAwtDialog (e.g. alert/decision/LOV dialog)
                // so synthetic messages never interfere with modal dialog focus or AWT window teardown.
                System.Collections.Generic.HashSet<uint> dialogPids = new System.Collections.Generic.HashSet<uint>();
                EnumWindows(delegate (IntPtr hWnd, IntPtr lParam)
                {
                    if (!IsWindowVisible(hWnd)) return true;
                    uint pid;
                    GetWindowThreadProcessId(hWnd, out pid);
                    if (!jrePids.Contains(pid)) return true;

                    StringBuilder csc = new StringBuilder(128);
                    GetClassName(hWnd, csc, 128);
                    if (csc.ToString().IndexOf("Dialog", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        dialogPids.Add(pid);
                    }
                    return true;
                }, IntPtr.Zero);

                EnumWindows(delegate (IntPtr hWnd, IntPtr lParam)
                {
                    if (!IsWindowVisible(hWnd)) return true;
                    uint pid;
                    GetWindowThreadProcessId(hWnd, out pid);
                    if (!jrePids.Contains(pid) || dialogPids.Contains(pid)) return true;

                    StringBuilder clsSb = new StringBuilder(128);
                    GetClassName(hWnd, clsSb, 128);
                    if (!string.Equals(clsSb.ToString(), "SunAwtFrame", StringComparison.Ordinal)) return true;

                    StringBuilder sb = new StringBuilder(256);
                    GetWindowText(hWnd, sb, 256);
                    string title = sb.ToString();

                    if (!string.IsNullOrEmpty(title) &&
                       (title.IndexOf("Oracle Applications", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        title.IndexOf("Oracle Developer Forms", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        title.IndexOf("Oracle Forms", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        title.IndexOf("Oracle 应用", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        title.IndexOf("EBSPROD", StringComparison.OrdinalIgnoreCase) >= 0))
                    {
                        // 1. Post to top-level SunAwtFrame
                        IntPtr pt1 = (IntPtr)((10 << 16) | 10);
                        IntPtr pt2 = (IntPtr)((10 << 16) | 11);
                        PostMessage(hWnd, WM_MOUSEMOVE, IntPtr.Zero, pt1);
                        PostMessage(hWnd, WM_MOUSEMOVE, IntPtr.Zero, pt2);

                        PostMessage(hWnd, WM_KEYDOWN, (IntPtr)VK_SHIFT, IntPtr.Zero);
                        PostMessage(hWnd, WM_KEYUP, (IntPtr)VK_SHIFT, unchecked((IntPtr)(int)0xC0000001));

                        // 2. Also post to visible internal SunAwtCanvas controls
                        EnumChildWindows(hWnd, delegate (IntPtr childHwnd, IntPtr lChild)
                        {
                            if (!IsWindowVisible(childHwnd)) return true;
                            StringBuilder csc = new StringBuilder(128);
                            GetClassName(childHwnd, csc, 128);
                            if (string.Equals(csc.ToString(), "SunAwtCanvas", StringComparison.Ordinal))
                            {
                                PostMessage(childHwnd, WM_MOUSEMOVE, IntPtr.Zero, pt1);
                                PostMessage(childHwnd, WM_MOUSEMOVE, IntPtr.Zero, pt2);
                            }
                            return true;
                        }, IntPtr.Zero);

                        pulsedCount++;
                    }
                    return true;
                }, IntPtr.Zero);
            }
            catch
            {
            }
            return pulsedCount;
        }

        public static void EnableHighDpi()
        {
            try
            {
                // Use PROCESS_SYSTEM_DPI_AWARE (1) instead of PROCESS_PER_MONITOR_DPI_AWARE (2).
                // Java 6 (jre6) was built in 2011 and crashes with EXCEPTION_ACCESS_VIOLATION in awt.dll
                // when receiving modern Windows 10/11 PerMonitorV2 WM_DPICHANGED messages on high-DPI laptops.
                // System DPI awareness keeps the UI sharp and clear while keeping Java 6 completely stable.
                SetProcessDpiAwareness(1);
            }
            catch
            {
                try
                {
                    SetProcessDPIAware();
                }
                catch
                {
                }
            }
        }

        #region Native Crash Interceptor & ExitProcess Protector

        public static volatile bool AllowProcessExit = false;

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr SetUnhandledExceptionFilter(UnhandledExceptionFilterCallback lpTopLevelExceptionFilter);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int UnhandledExceptionFilterCallback(IntPtr ExceptionInfo);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Ansi)]
        private static extern IntPtr GetModuleHandle(string lpModuleName);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Ansi)]
        private static extern IntPtr GetProcAddress(IntPtr hModule, string lpProcName);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool VirtualProtect(IntPtr lpAddress, UIntPtr dwSize, uint flNewProtect, out uint lpflOldProtect);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool FlushInstructionCache(IntPtr hProcess, IntPtr lpBaseAddress, UIntPtr dwSize);

        [DllImport("kernel32.dll")]
        private static extern IntPtr GetCurrentProcess();

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetModuleHandleEx(uint dwFlags, IntPtr lpModuleName, out IntPtr phModule);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Auto)]
        private static extern int GetModuleFileName(IntPtr hModule, StringBuilder lpFilename, int nSize);

        [DllImport("kernel32.dll")]
        private static extern void ExitProcess(uint uExitCode);

        private const uint PAGE_EXECUTE_READWRITE = 0x40;
        private const uint GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS = 4;

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate void ExitProcessDelegate(uint uExitCode);

        private static readonly object exitHookLock = new object();
        private static volatile bool exitHookInstalled = false;
        private static UnhandledExceptionFilterCallback uefCallback;
        private static ExitProcessDelegate exitProcessHookDelegate;
        private static byte[] originalExitProcessBytes = new byte[5];
        private static IntPtr pExitProcess = IntPtr.Zero;

        public static void InstallNativeCrashHandler()
        {
            try
            {
                // 1. Register top-level unhandled exception filter (only fires for genuinely unhandled crashes,
                // avoiding First-Chance VEH deadlocks on normal JVM/CLR 0xC0000005 checks).
                uefCallback = new UnhandledExceptionFilterCallback(OnUnhandledNativeException);
                SetUnhandledExceptionFilter(uefCallback);

                // 2. Install ExitProcess hook to prevent external DLLs / MSHTML from abruptly terminating the browser
                IntPtr hKernel32 = GetModuleHandle("kernel32.dll");
                if (hKernel32 != IntPtr.Zero)
                {
                    pExitProcess = GetProcAddress(hKernel32, "ExitProcess");
                    if (pExitProcess != IntPtr.Zero)
                    {
                        Marshal.Copy(pExitProcess, originalExitProcessBytes, 0, 5);

                        exitProcessHookDelegate = new ExitProcessDelegate(HookedExitProcess);
                        IntPtr pHook = Marshal.GetFunctionPointerForDelegate(exitProcessHookDelegate);

                        int offset = (int)pHook - (int)pExitProcess - 5;
                        byte[] patch = new byte[5];
                        patch[0] = 0xE9; // JMP opcode
                        BitConverter.GetBytes(offset).CopyTo(patch, 1);

                        uint oldProt;
                        if (VirtualProtect(pExitProcess, (UIntPtr)5, PAGE_EXECUTE_READWRITE, out oldProt))
                        {
                            Marshal.Copy(patch, 0, pExitProcess, 5);
                            FlushInstructionCache(GetCurrentProcess(), pExitProcess, (UIntPtr)5);
                            VirtualProtect(pExitProcess, (UIntPtr)5, oldProt, out oldProt);
                            exitHookInstalled = true;
                            Log("System", "ExitProcess hook installed successfully.");
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Log("CrashHandlerInit", ex.Message);
            }
        }

        /// <summary>
        /// Authorizes normal process termination and restores kernel32!ExitProcess before CLR shutdown
        /// so CorExitProcess does not re-enter the managed hook delegate (which causes 0xC0020001).
        /// </summary>
        public static void RestoreExitProcessHook()
        {
            AllowProcessExit = true;
            try
            {
                lock (exitHookLock)
                {
                    if (!exitHookInstalled || pExitProcess == IntPtr.Zero) return;
                    uint oldProt;
                    if (VirtualProtect(pExitProcess, (UIntPtr)5, PAGE_EXECUTE_READWRITE, out oldProt))
                    {
                        Marshal.Copy(originalExitProcessBytes, 0, pExitProcess, 5);
                        FlushInstructionCache(GetCurrentProcess(), pExitProcess, (UIntPtr)5);
                        VirtualProtect(pExitProcess, (UIntPtr)5, oldProt, out oldProt);
                        exitHookInstalled = false;
                    }
                }
            }
            catch
            {
            }
        }

        private static int OnUnhandledNativeException(IntPtr pExceptionInfo)
        {
            try
            {
                if (pExceptionInfo == IntPtr.Zero) return 0;

                IntPtr pRecord = Marshal.ReadIntPtr(pExceptionInfo, 0);
                if (pRecord == IntPtr.Zero) return 0;

                uint code = (uint)Marshal.ReadInt32(pRecord, 0);
                IntPtr addr = Marshal.ReadIntPtr(pRecord, 12); // ExceptionAddress (32-bit x86)
                string modName = GetModuleNameFromAddress(addr);

                string msg = string.Format("[UNHANDLED NATIVE CRASH] Code: 0x{0:X8}, Address: 0x{1:X8}, Module: {2}", code, (int)addr, modName);
                Log("NativeCrash", msg);
                AppendRotatedLog("crash.log", string.Format("[{0:yyyy-MM-dd HH:mm:ss}] {1}\r\n", DateTime.Now, msg));
            }
            catch {}
            return 0; // EXCEPTION_CONTINUE_SEARCH
        }

        private static void HookedExitProcess(uint uExitCode)
        {
            try
            {
                if (AllowProcessExit)
                {
                    Log("ExitProcess", string.Format("Legitimate exit confirmed with code {0}. Exiting cleanly.", uExitCode));
                    RestoreExitProcessHook();
                    ExitProcess(uExitCode);
                    return;
                }

                // If exit was NOT requested by the user, block it!
                Log("ExitProcess", string.Format("BLOCKED unauthorized ExitProcess(code={0})! Application remains alive.", uExitCode));
            }
            catch (Exception ex)
            {
                Log("HookedExitProcess", ex.Message);
            }
        }

        private static string GetModuleNameFromAddress(IntPtr addr)
        {
            try
            {
                IntPtr hMod;
                if (GetModuleHandleEx(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS, addr, out hMod) && hMod != IntPtr.Zero)
                {
                    StringBuilder sb = new StringBuilder(260);
                    if (GetModuleFileName(hMod, sb, sb.Capacity) > 0)
                    {
                        return System.IO.Path.GetFileName(sb.ToString());
                    }
                }
            }
            catch {}
            return "UnknownModule";
        }

        private static readonly object logLock = new object();

        public static void Log(string category, string message)
        {
            string line = string.Format("[{0:yyyy-MM-dd HH:mm:ss.fff}] [{1}] {2}\r\n", DateTime.Now, category, message);
            AppendRotatedLog("debug.log", line);
        }

        public static void AppendRotatedLog(string fileName, string line)
        {
            try
            {
                string path = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, fileName);
                lock (logLock)
                {
                    // Rotate at 5 MB so long-running sessions never fill the disk
                    System.IO.FileInfo fi = new System.IO.FileInfo(path);
                    if (fi.Exists && fi.Length > 5 * 1024 * 1024)
                    {
                        string old = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, fileName + ".old");
                        if (System.IO.File.Exists(old)) System.IO.File.Delete(old);
                        System.IO.File.Move(path, old);
                    }
                    System.IO.File.AppendAllText(path, line, Encoding.UTF8);
                }
            }
            catch {}
        }

        #endregion
    }
}
