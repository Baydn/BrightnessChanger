using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace BrightnessChanger;

public partial class MainWindow : Window
{
    private readonly ObservableCollection<DisplayMonitor> _monitors = new();
    private readonly DispatcherTimer _displayChangeTimer;
    private bool _loading;
    private bool _refreshQueued;
    private bool _suppressMaster;
    private long _lastSync;
    private string _signature = "";
    private double _dragOffset;

    public MainWindow()
    {
        InitializeComponent();
        MonitorList.ItemsSource = _monitors;

        // Device events arrive in bursts while Windows reconfigures displays; act once they settle.
        _displayChangeTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1200) };
        _displayChangeTimer.Tick += async (_, _) => { _displayChangeTimer.Stop(); await CheckForDisplayChangesAsync(); };

        SourceInitialized += OnSourceInitialized;
        Loaded += async (_, _) => await RefreshAsync(silent: false);
        Activated += OnActivated;
        Closed += (_, _) => { foreach (var m in _monitors) m.Dispose(); };
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        int on = 1, round = 2;
        Native.DwmSetWindowAttribute(hwnd, Native.DWMWA_USE_IMMERSIVE_DARK_MODE, ref on, sizeof(int));
        Native.DwmSetWindowAttribute(hwnd, Native.DWMWA_WINDOW_CORNER_PREFERENCE, ref round, sizeof(int));

        var source = HwndSource.FromHwnd(hwnd);
        // Windows 11 22H2+: Mica backdrop. Older systems keep the solid background.
        if (Environment.OSVersion.Version.Build >= 22621)
        {
            int mica = 2; // DWMSBT_MAINWINDOW
            if (Native.DwmSetWindowAttribute(hwnd, Native.DWMWA_SYSTEMBACKDROP_TYPE, ref mica, sizeof(int)) == 0)
            {
                Background = Brushes.Transparent;
                source.CompositionTarget.BackgroundColor = Colors.Transparent;
            }
        }
        source.AddHook(WndProc);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        // Monitor plugged/unplugged, powered on/off, resolution or arrangement changed.
        if (msg == Native.WM_DISPLAYCHANGE || (msg == Native.WM_DEVICECHANGE && wParam == Native.DBT_DEVNODES_CHANGED))
        {
            _displayChangeTimer.Stop();
            _displayChangeTimer.Start();
        }
        return IntPtr.Zero;
    }

    /// <summary>Re-detects only if the set of displays actually changed (cheap check, no DDC traffic).</summary>
    private async Task CheckForDisplayChangesAsync()
    {
        string signature = await Task.Run(MonitorService.GetSignature);
        if (signature != _signature) await RefreshAsync(silent: true);
    }

    /// <param name="silent">Keep the current cards on screen until the new ones are ready (no spinner, no flicker).</param>
    private async Task RefreshAsync(bool silent)
    {
        if (_loading) { _refreshQueued = true; return; }
        _loading = true;
        RefreshButton.IsEnabled = false;

        var old = _monitors.ToList();
        if (!silent)
        {
            MasterCard.Visibility = Visibility.Collapsed;
            EmptyText.Visibility = Visibility.Collapsed;
            LoadingPanel.Visibility = Visibility.Visible;
            SpinnerRotate.BeginAnimation(RotateTransform.AngleProperty,
                new DoubleAnimation(0, 360, TimeSpan.FromSeconds(0.9)) { RepeatBehavior = RepeatBehavior.Forever });
            _monitors.Clear();
        }

        List<DisplayMonitor> found;
        string signature = "";
        try
        {
            (found, signature) = await Task.Run(() =>
            {
                if (!silent) foreach (var m in old) m.Dispose();
                string sig = MonitorService.GetSignature();
                return (MonitorService.Detect(), sig);
            });
        }
        catch
        {
            found = new();
        }

        if (silent)
        {
            _monitors.Clear();
            _ = Task.Run(() => { foreach (var m in old) m.Dispose(); });
        }
        foreach (var m in found) _monitors.Add(m);

        SpinnerRotate.BeginAnimation(RotateTransform.AngleProperty, null);
        LoadingPanel.Visibility = Visibility.Collapsed;

        var supported = found.Where(m => m.IsSupported).ToList();
        if (supported.Count > 1)
        {
            _suppressMaster = true;
            MasterSlider.Value = Math.Round(supported.Average(m => m.Brightness));
            _suppressMaster = false;
            MasterCard.Visibility = Visibility.Visible;
        }
        else
        {
            MasterCard.Visibility = Visibility.Collapsed;
        }
        EmptyText.Visibility = found.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        _signature = signature;
        _lastSync = Environment.TickCount64;
        RefreshButton.IsEnabled = true;
        _loading = false;

        if (_refreshQueued)
        {
            _refreshQueued = false;
            _displayChangeTimer.Stop();
            _displayChangeTimer.Start();
        }
    }

    /// <summary>
    /// When the window regains focus: catch display changes that happened while it was in the background,
    /// and pick up brightness changed elsewhere (monitor buttons, Fn keys).
    /// </summary>
    private async void OnActivated(object? sender, EventArgs e)
    {
        if (_loading || Environment.TickCount64 - _lastSync < 3000) return;
        _lastSync = Environment.TickCount64;

        string signature = await Task.Run(MonitorService.GetSignature);
        if (signature != _signature)
        {
            await RefreshAsync(silent: true);
            return;
        }

        var snapshot = _monitors.Where(m => m.IsSupported).ToArray();
        if (snapshot.Length == 0) return;

        var values = await Task.Run(() =>
        {
            var result = new int?[snapshot.Length];
            Parallel.For(0, snapshot.Length, i => result[i] = snapshot[i].ReadHardware());
            return result;
        });

        for (int i = 0; i < snapshot.Length; i++)
            if (values[i] is int v) snapshot[i].ApplyHardwareValue(v);
    }

    private void MasterSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_suppressMaster) return;
        foreach (var m in _monitors)
            if (m.IsSupported) m.Brightness = e.NewValue;
    }

    // ---- Slider: press anywhere on the bar, jump there, and keep dragging without letting go ----

    private void Slider_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not Slider { IsEnabled: true } slider || GetTrack(slider) is not Track track) return;

        double atPointer = track.ValueFromPoint(e.GetPosition(track));
        if (IsOnThumb(e.OriginalSource as DependencyObject))
        {
            // Grabbed the knob itself: keep the grab point so it doesn't jump.
            _dragOffset = atPointer - slider.Value;
        }
        else
        {
            _dragOffset = 0;
            slider.Value = Math.Clamp(Math.Round(atPointer), slider.Minimum, slider.Maximum);
        }

        slider.CaptureMouse();
        e.Handled = true;
    }

    private void Slider_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (sender is not Slider slider || !slider.IsMouseCaptured) return;
        if (e.LeftButton != MouseButtonState.Pressed) { slider.ReleaseMouseCapture(); return; }
        if (GetTrack(slider) is not Track track) return;

        slider.Value = Math.Clamp(Math.Round(track.ValueFromPoint(e.GetPosition(track)) - _dragOffset), slider.Minimum, slider.Maximum);
        e.Handled = true;
    }

    private void Slider_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is Slider slider && slider.IsMouseCaptured)
        {
            slider.ReleaseMouseCapture();
            e.Handled = true;
        }
    }

    private void Slider_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (sender is not Slider { IsEnabled: true } slider) return;
        slider.Value = Math.Clamp(slider.Value + (e.Delta > 0 ? 2 : -2), slider.Minimum, slider.Maximum);
        e.Handled = true;
    }

    private static Track? GetTrack(Slider slider) => slider.Template?.FindName("PART_Track", slider) as Track;

    private static bool IsOnThumb(DependencyObject? d)
    {
        while (d is not null and not Slider)
        {
            if (d is Thumb) return true;
            d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        }
        return false;
    }

    // ---- Buttons ----

    private void Identify_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is DisplayMonitor m) IdentifyOverlay.Show(m);
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await RefreshAsync(silent: false);
    private void Minimize_Click(object sender, RoutedEventArgs e) => SystemCommands.MinimizeWindow(this);
    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
