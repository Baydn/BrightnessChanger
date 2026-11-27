using System.Management;
using static BrightnessChanger.Native;

namespace BrightnessChanger;

/// <summary>A way of reading and writing one display's brightness (0-100%).</summary>
internal interface IBrightnessBackend : IDisposable
{
    string Kind { get; }
    bool TryRead(out int percent);
    bool Write(int percent);
}

/// <summary>External monitors over DDC/CI (VCP code 0x10).</summary>
internal sealed class DdcBackend : IBrightnessBackend
{
    // DDC/CI hosts must leave ~50 ms between commands; slower monitors drop commands sent sooner.
    private const int CommandGapMs = 60;

    private readonly IntPtr _handle;
    private readonly uint _max;
    private long _lastCommand;

    private DdcBackend(IntPtr handle, uint max) { _handle = handle; _max = max; _lastCommand = Environment.TickCount64; }

    public string Kind => "DDC/CI";

    private void Pace()
    {
        long wait = CommandGapMs - (Environment.TickCount64 - _lastCommand);
        if (wait > 0) Thread.Sleep((int)wait);
    }

    public static DdcBackend? TryCreate(IntPtr handle, out int percent)
    {
        // DDC/CI is a slow, flaky I2C link; a couple of retries makes detection reliable.
        for (int attempt = 0; attempt < 3; attempt++)
        {
            if (GetVCPFeatureAndVCPFeatureReply(handle, VCP_BRIGHTNESS, IntPtr.Zero, out uint cur, out uint max) && max > 0)
            {
                percent = (int)Math.Round(Math.Min(cur, max) * 100.0 / max);
                return new DdcBackend(handle, max);
            }
            Thread.Sleep(40);
        }
        percent = 0;
        return null;
    }

    public bool TryRead(out int percent)
    {
        for (int attempt = 0; attempt < 2; attempt++)
        {
            Pace();
            bool ok = GetVCPFeatureAndVCPFeatureReply(_handle, VCP_BRIGHTNESS, IntPtr.Zero, out uint cur, out uint max);
            _lastCommand = Environment.TickCount64;
            if (ok && max > 0)
            {
                percent = (int)Math.Round(Math.Min(cur, max) * 100.0 / max);
                return true;
            }
        }
        percent = 0;
        return false;
    }

    public bool Write(int percent)
    {
        uint value = (uint)Math.Round(percent * _max / 100.0);
        for (int attempt = 0; attempt < 3; attempt++)
        {
            Pace();
            bool ok = SetVCPFeature(_handle, VCP_BRIGHTNESS, value);
            _lastCommand = Environment.TickCount64;
            if (ok) return true;
        }
        return false;
    }

    public void Dispose() => DestroyPhysicalMonitor(_handle);
}

/// <summary>Built-in laptop panels via WMI (WmiMonitorBrightness).</summary>
internal sealed class WmiBackend : IBrightnessBackend
{
    private readonly ManagementScope _scope;
    private readonly ManagementObject _methods;
    private readonly ManagementBaseObject _setParams;
    private readonly string _instanceName;

    private WmiBackend(ManagementScope scope, ManagementObject methods, string instanceName)
    {
        _scope = scope;
        _methods = methods;
        _instanceName = instanceName;
        _setParams = methods.GetMethodParameters("WmiSetBrightness");
        _setParams["Timeout"] = 0u;
    }

    public string Kind => "Built-in";

    public static WmiBackend? TryCreate(out int percent)
    {
        percent = 0;
        try
        {
            var scope = new ManagementScope(@"root\WMI");
            scope.Connect();

            string? instance = null;
            using (var s = new ManagementObjectSearcher(scope,
                new ObjectQuery("SELECT InstanceName, CurrentBrightness FROM WmiMonitorBrightness WHERE Active=TRUE")))
            using (var results = s.Get())
            {
                foreach (ManagementObject o in results)
                {
                    using (o)
                    {
                        instance = o["InstanceName"] as string;
                        percent = Convert.ToInt32(o["CurrentBrightness"]);
                    }
                    break;
                }
            }
            if (instance is null) return null;

            using var ms = new ManagementObjectSearcher(scope,
                new ObjectQuery("SELECT * FROM WmiMonitorBrightnessMethods WHERE Active=TRUE"));
            using var methodResults = ms.Get();
            foreach (ManagementObject m in methodResults)
            {
                if ((m["InstanceName"] as string) == instance)
                    return new WmiBackend(scope, m, instance);
                m.Dispose();
            }
        }
        catch
        {
            // No WMI brightness provider (typical for desktops).
        }
        return null;
    }

    public bool TryRead(out int percent)
    {
        percent = 0;
        try
        {
            using var s = new ManagementObjectSearcher(_scope,
                new ObjectQuery("SELECT InstanceName, CurrentBrightness FROM WmiMonitorBrightness WHERE Active=TRUE"));
            using var results = s.Get();
            foreach (ManagementObject o in results)
            {
                using (o)
                {
                    if ((o["InstanceName"] as string) == _instanceName)
                    {
                        percent = Convert.ToInt32(o["CurrentBrightness"]);
                        return true;
                    }
                }
            }
        }
        catch { }
        return false;
    }

    public bool Write(int percent)
    {
        try
        {
            _setParams["Brightness"] = (byte)Math.Clamp(percent, 0, 100);
            _methods.InvokeMethod("WmiSetBrightness", _setParams, null);
            return true;
        }
        catch { return false; }
    }

    public void Dispose()
    {
        _setParams.Dispose();
        _methods.Dispose();
    }
}
