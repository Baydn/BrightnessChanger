using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;

namespace BrightnessChanger;

public partial class App : Application
{
    private const string MutexName = @"Local\BrightnessChanger.SingleInstance";
    private Mutex? _mutex;

    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hwnd, int cmd);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hwnd);

    protected override void OnStartup(StartupEventArgs e)
    {
        bool silent = e.Args.Any(a => a.Equals("--silent", StringComparison.OrdinalIgnoreCase));

        if (e.Args.Any(a => a.Equals("--uninstall", StringComparison.OrdinalIgnoreCase)))
        {
            Installer.RunUninstall(silent);
            Shutdown();
            return;
        }

        if (Installer.IsSetupExe)
        {
            if (silent)
            {
                try { Installer.Install(Installer.HasDesktopShortcut); Shutdown(0); }
                catch { Shutdown(1); }
                return;
            }
            base.OnStartup(e);
            new SetupWindow().Show();
            return;
        }

        _mutex = new Mutex(true, MutexName, out bool isFirst);
        if (!isFirst)
        {
            // Already running (e.g. taskbar icon clicked again): bring the existing window forward.
            using var current = Process.GetCurrentProcess();
            foreach (var p in Process.GetProcessesByName(current.ProcessName))
            {
                using (p)
                {
                    if (p.Id == current.Id || p.MainWindowHandle == IntPtr.Zero) continue;
                    if (IsIconic(p.MainWindowHandle)) ShowWindow(p.MainWindowHandle, 9 /* SW_RESTORE */);
                    SetForegroundWindow(p.MainWindowHandle);
                    break;
                }
            }
            _mutex.Dispose();
            _mutex = null;
            Shutdown();
            return;
        }

        base.OnStartup(e);
        new MainWindow().Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _mutex?.ReleaseMutex();
        _mutex?.Dispose();
        base.OnExit(e);
    }
}
