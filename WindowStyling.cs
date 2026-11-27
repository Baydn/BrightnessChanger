using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace BrightnessChanger;

internal static class WindowStyling
{
    /// <summary>Dark title, rounded corners and (on Windows 11 22H2+) the Mica backdrop.</summary>
    public static HwndSource Apply(Window window)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        int on = 1, round = 2;
        Native.DwmSetWindowAttribute(hwnd, Native.DWMWA_USE_IMMERSIVE_DARK_MODE, ref on, sizeof(int));
        Native.DwmSetWindowAttribute(hwnd, Native.DWMWA_WINDOW_CORNER_PREFERENCE, ref round, sizeof(int));

        var source = HwndSource.FromHwnd(hwnd);
        if (Environment.OSVersion.Version.Build >= 22621)
        {
            int mica = 2; // DWMSBT_MAINWINDOW
            if (Native.DwmSetWindowAttribute(hwnd, Native.DWMWA_SYSTEMBACKDROP_TYPE, ref mica, sizeof(int)) == 0)
            {
                window.Background = Brushes.Transparent;
                source.CompositionTarget.BackgroundColor = Colors.Transparent;
            }
        }
        return source;
    }
}
