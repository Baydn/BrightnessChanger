using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace BrightnessChanger;

/// <summary>
/// One physical display. Slider changes are coalesced: only the most recent value is sent
/// to the hardware, on a background thread, so dragging never blocks the UI or floods DDC/CI.
/// </summary>
public sealed class DisplayMonitor : INotifyPropertyChanged, IDisposable
{
    private readonly IBrightnessBackend? _backend;
    private readonly object _gate = new();
    private int _pending = -1;
    private int _pumping;
    private bool _disposed;
    private long _lastUserChange;
    private double _brightness;

    internal DisplayMonitor(int number, Native.RECT bounds, string name, string details, bool isPrimary, bool isInternal,
        IBrightnessBackend? backend, int initialPercent)
    {
        Number = number;
        Bounds = bounds;
        Name = name;
        Details = details;
        IsPrimary = isPrimary;
        IsInternal = isInternal;
        _backend = backend;
        _brightness = initialPercent;
    }

    public int Number { get; }
    internal Native.RECT Bounds { get; }
    public string Name { get; }
    public string Details { get; }
    public bool IsPrimary { get; }
    public bool IsInternal { get; }
    public bool IsSupported => _backend is not null;

    // Segoe Fluent Icons: Laptop / TVMonitor
    public string Glyph => IsInternal ? "" : "";

    public double Brightness
    {
        get => _brightness;
        set
        {
            value = Math.Clamp(Math.Round(value), 0, 100);
            if (value == _brightness) return;
            _brightness = value;
            OnPropertyChanged();
            _lastUserChange = Environment.TickCount64;
            RequestWrite((int)value);
        }
    }

    private void RequestWrite(int percent)
    {
        if (_backend is null) return;
        Volatile.Write(ref _pending, percent);
        if (Interlocked.CompareExchange(ref _pumping, 1, 0) == 0)
            ThreadPool.QueueUserWorkItem(static m => m.Pump(), this, preferLocal: false);
    }

    private void Pump()
    {
        int lastWritten = -1, verifyAttempts = 0;
        while (true)
        {
            int value = Interlocked.Exchange(ref _pending, -1);
            if (value < 0)
            {
                // Burst finished: confirm the final value actually stuck, and resend if the monitor dropped it.
                if (lastWritten >= 0)
                {
                    bool resent = false;
                    lock (_gate)
                    {
                        if (_disposed) { Volatile.Write(ref _pumping, 0); return; }
                        if (verifyAttempts < 3 && _backend!.TryRead(out int actual) && Math.Abs(actual - lastWritten) > 1)
                        {
                            _backend.Write(lastWritten);
                            verifyAttempts++;
                            resent = true;
                        }
                    }
                    if (resent) continue;
                    lastWritten = -1;
                }

                Volatile.Write(ref _pumping, 0);
                // A new value may have arrived between the exchange and releasing the flag.
                if (Volatile.Read(ref _pending) < 0 || Interlocked.CompareExchange(ref _pumping, 1, 0) != 0)
                    return;
                continue;
            }
            lock (_gate)
            {
                if (_disposed) { Volatile.Write(ref _pumping, 0); return; }
                _backend!.Write(value);
            }
            lastWritten = value;
            verifyAttempts = 0;
        }
    }

    /// <summary>Reads the current hardware value (blocking; call off the UI thread).</summary>
    internal int? ReadHardware()
    {
        if (_backend is null) return null;
        lock (_gate)
        {
            if (_disposed) return null;
            return _backend.TryRead(out int v) ? v : null;
        }
    }

    /// <summary>Applies a value read from hardware unless the user is mid-adjustment.</summary>
    internal void ApplyHardwareValue(int percent)
    {
        if (Volatile.Read(ref _pumping) == 1 || Environment.TickCount64 - _lastUserChange < 2000) return;
        if (percent == _brightness) return;
        _brightness = percent;
        OnPropertyChanged(nameof(Brightness));
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _backend?.Dispose();
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
