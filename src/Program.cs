using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;

[assembly: System.Reflection.AssemblyTitle("InputSplice")]
[assembly: System.Reflection.AssemblyProduct("InputSplice")]
[assembly: System.Reflection.AssemblyVersion(InputSplice.Program.Version + ".0")]
[assembly: System.Reflection.AssemblyFileVersion(InputSplice.Program.Version + ".0")]

namespace InputSplice
{
    static class Program
    {
        public const string Version = "1.0.3";

        [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr context);
        [DllImport("shcore.dll")] static extern int SetProcessDpiAwareness(int awareness);
        [DllImport("shcore.dll")] static extern int GetProcessDpiAwareness(IntPtr process, out int awareness);

        public static bool PerMonitorDpi()
        {
            int awareness;
            return GetProcessDpiAwareness(IntPtr.Zero, out awareness) == 0 && awareness == 2;
        }

        public static void Dpi()
        {
            try { if (SetProcessDpiAwarenessContext(new IntPtr(-4))) return; }
            catch (EntryPointNotFoundException) { }
            SetProcessDpiAwareness(2);
        }

        [STAThread]
        static void Main()
        {
            Dpi();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainWindow());
        }
    }
}
