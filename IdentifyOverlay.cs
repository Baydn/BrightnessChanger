using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace BrightnessChanger;

/// <summary>Briefly shows a big display number in the middle of a monitor, like Windows' "Identify".</summary>
internal static class IdentifyOverlay
{
    private const uint SWP_NOSIZE = 0x1, SWP_NOZORDER = 0x4, SWP_NOACTIVATE = 0x10;

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hwnd, out Native.RECT rect);

    public static void Show(DisplayMonitor monitor)
    {
        var label = new TextBlock
        {
            Text = monitor.Number.ToString(),
            FontFamily = new FontFamily("Segoe UI Variable Display, Segoe UI"),
            FontSize = 110,
            FontWeight = FontWeights.SemiBold,
            Foreground = new LinearGradientBrush(Color.FromRgb(0xFF, 0xD1, 0x66), Color.FromRgb(0xFF, 0x8F, 0x3F), 45),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, -14, 0, 0),
        };
        var caption = new TextBlock
        {
            Text = monitor.Name,
            FontSize = 15,
            Foreground = new SolidColorBrush(Color.FromArgb(0xB0, 0xFF, 0xFF, 0xFF)),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(12, 0, 12, 22),
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        var card = new Border
        {
            CornerRadius = new CornerRadius(28),
            Background = new SolidColorBrush(Color.FromArgb(0xF0, 0x1C, 0x1C, 0x20)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF)),
            BorderThickness = new Thickness(1),
            Child = new Grid { Children = { label, caption } },
        };

        var window = new Window
        {
            Width = 240,
            Height = 240,
            WindowStyle = WindowStyle.None,
            AllowsTransparency = true,
            Background = Brushes.Transparent,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            ShowActivated = false,
            Topmost = true,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -10000,
            Top = -10000,
            Content = card,
            Opacity = 0,
        };

        window.SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            var b = monitor.Bounds;
            int cx = (b.Left + b.Right) / 2, cy = (b.Top + b.Bottom) / 2;
            // Move onto the target monitor first so WPF rescales for its DPI, then center using the real pixel size.
            SetWindowPos(hwnd, IntPtr.Zero, cx, cy, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
            GetWindowRect(hwnd, out var r);
            int w = r.Right - r.Left, h = r.Bottom - r.Top;
            SetWindowPos(hwnd, IntPtr.Zero, cx - w / 2, cy - h / 2, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
        };

        window.Show();
        window.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(150)));

        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.6) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(250));
            fade.Completed += (_, _) => window.Close();
            window.BeginAnimation(UIElement.OpacityProperty, fade);
        };
        timer.Start();
    }
}
