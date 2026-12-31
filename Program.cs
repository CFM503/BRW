using System;
using System.IO;
using System.Windows.Forms;

namespace EBSBrowser
{
    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            // Set up global crash catchers to prevent silent crashes and record diagnostic logs
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += delegate (object sender, System.Threading.ThreadExceptionEventArgs e)
            {
                LogCrash("ThreadException", e.Exception);
            };

            AppDomain.CurrentDomain.UnhandledException += delegate (object sender, UnhandledExceptionEventArgs e)
            {
                LogCrash("AppDomainUnhandledException", e.ExceptionObject as Exception);
            };

            // 0. Install Vectored Exception Handler and ExitProcess protector
            NativeMethods.InstallNativeCrashHandler();
            NativeMethods.Log("Startup", "EBS Dedicated Browser initializing (x86)...");

            // 1. Disable DEP for this 32-bit process so Java 6 JIT & native thunks execute safely
            NativeMethods.DisableDEP();

            // Allow legitimate exits via Application.Exit / Environment.Exit and unhook ExitProcess before CLR teardown
            Application.ApplicationExit += delegate { NativeMethods.RestoreExitProcessHook(); };
            AppDomain.CurrentDomain.ProcessExit += delegate { NativeMethods.RestoreExitProcessHook(); };

            // 2. Clean orphaned/hung Java processes unless another EBSBrowser instance is running
            NativeMethods.CleanZombieJavaProcesses(true);

            // 3. Ensure Java 6 bin and client runtime folders are first in process PATH
            try
            {
                string javaBin = @"C:\Program Files (x86)\Java\jre6\bin";
                string javaClient = @"C:\Program Files (x86)\Java\jre6\bin\client";
                string curPath = Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.Process) ?? "";
                Environment.SetEnvironmentVariable("PATH", javaBin + ";" + javaClient + ";" + curPath, EnvironmentVariableTarget.Process);
            }
            catch {}

            // 4. Force Java 2D software rendering and disable DPI awareness.
            // IMPORTANT: Do NOT include -Xmx/-Xms here! jp2iexp.dll creates a small in-process bridge JVM
            // inside 32-bit EBSBrowser.exe with -Xmx32m. Putting -Xmx256m/-Xmx512m in _JAVA_OPTIONS overrides
            // -Xmx32m and can fail contiguous heap reservation in the 2GB x86 address space (triggering a JRE 6u27
            // bug that crashes in jvm.dll!GenCollectedHeap::tlab_capacity). Setting _JAVA_OPTIONS without -Xmx/-Xms
            // also neutralizes any system-wide _JAVA_OPTIONS (e.g. -Xmx512m), while out-of-process jp2launcher.exe
            // keeps its own heap settings from deployment.properties.
            string javaOpts = "-Dsun.java2d.noddraw=true -Dsun.java2d.d3d=false -Dsun.java2d.dpiaware=false";
            Environment.SetEnvironmentVariable("_JAVA_OPTIONS", javaOpts, EnvironmentVariableTarget.Process);
            Environment.SetEnvironmentVariable("JAVA_TOOL_OPTIONS", null, EnvironmentVariableTarget.Process);

            // 5. Enable System DPI awareness for sharp UI on high-res laptop screens without PerMonitorV2 crashes
            NativeMethods.EnableHighDpi();

            // 6. Configure IE11 emulation, DOM storage, Edge redirection prevention, and Java plug-in settings
            WebBrowserFeatures.ConfigureRegistryFeatures();

            // 7. Start WinForms
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            string startUrl = (args != null && args.Length > 0 && !string.IsNullOrEmpty(args[0])) ? args[0] : null;
            Application.Run(new MainForm(startUrl));
        }

        private static void LogCrash(string category, Exception ex)
        {
            try
            {
                string log = string.Format("[{0:yyyy-MM-dd HH:mm:ss}] {1}: {2}\r\n", DateTime.Now, category, ex != null ? ex.ToString() : "Unknown exception");
                NativeMethods.AppendRotatedLog("crash.log", log);
                NativeMethods.Log("ManagedException", log);
            }
            catch
            {
            }
        }
    }
}
