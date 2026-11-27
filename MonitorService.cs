using static BrightnessChanger.Native;

namespace BrightnessChanger;

internal static class MonitorService
{
    private sealed class Candidate
    {
        public IntPtr Handle;
        public string GdiName = "";
        public RECT Bounds;
        public bool IsPrimary;
        public string FriendlyName = "";
        public bool IsInternal;
        public IBrightnessBackend? Backend;
        public int Percent;
    }

    /// <summary>Finds all displays and probes brightness support. Blocking; run off the UI thread.</summary>
    public static List<DisplayMonitor> Detect()
    {
        var targets = GetDisplayTargets();

        var monitors = new List<(IntPtr Handle, MONITORINFOEX Info)>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr h, IntPtr _, ref RECT _, IntPtr _) =>
        {
            var mi = new MONITORINFOEX { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<MONITORINFOEX>() };
            if (GetMonitorInfo(h, ref mi)) monitors.Add((h, mi));
            return true;
        }, IntPtr.Zero);

        // Left-to-right, as arranged in Windows display settings.
        monitors.Sort((a, b) => a.Info.rcMonitor.Left != b.Info.rcMonitor.Left
            ? a.Info.rcMonitor.Left.CompareTo(b.Info.rcMonitor.Left)
            : a.Info.rcMonitor.Top.CompareTo(b.Info.rcMonitor.Top));

        var candidates = new List<Candidate>();
        foreach (var (hMon, info) in monitors)
        {
            targets.TryGetValue(info.szDevice, out var target);
            var physical = Array.Empty<PHYSICAL_MONITOR>();
            if (GetNumberOfPhysicalMonitorsFromHMONITOR(hMon, out uint count) && count > 0)
            {
                physical = new PHYSICAL_MONITOR[count];
                if (!GetPhysicalMonitorsFromHMONITOR(hMon, count, physical))
                    physical = Array.Empty<PHYSICAL_MONITOR>();
            }

            if (physical.Length == 0) physical = [new PHYSICAL_MONITOR()];

            foreach (var pm in physical)
            {
                candidates.Add(new Candidate
                {
                    Handle = pm.hPhysicalMonitor,
                    GdiName = info.szDevice,
                    Bounds = info.rcMonitor,
                    IsPrimary = (info.dwFlags & MONITORINFOF_PRIMARY) != 0,
                    FriendlyName = target.Name ?? "",
                    IsInternal = target.IsInternal,
                });
            }
        }

        // Probe DDC/CI on all monitors in parallel; each probe can take tens of milliseconds.
        Parallel.ForEach(candidates, c =>
        {
            if (c.Handle == IntPtr.Zero) return;
            var ddc = DdcBackend.TryCreate(c.Handle, out int pct);
            if (ddc is not null) { c.Backend = ddc; c.Percent = pct; }
        });

        // Built-in laptop panels don't speak DDC/CI; use WMI for those.
        var needsWmi = candidates.FirstOrDefault(c => c.Backend is null && c.IsInternal)
                       ?? (targets.Count == 0 ? candidates.FirstOrDefault(c => c.Backend is null) : null);
        if (needsWmi is not null)
        {
            var wmi = WmiBackend.TryCreate(out int pct);
            if (wmi is not null)
            {
                needsWmi.Backend = wmi;
                needsWmi.Percent = pct;
                needsWmi.IsInternal = true;
            }
        }

        var result = new List<DisplayMonitor>(candidates.Count);
        int index = 1;
        foreach (var c in candidates)
        {
            if (c.Backend is not DdcBackend && c.Handle != IntPtr.Zero)
                DestroyPhysicalMonitor(c.Handle);

            string name = !string.IsNullOrWhiteSpace(c.FriendlyName) ? c.FriendlyName
                        : c.IsInternal ? "Built-in display"
                        : $"Display {index}";

            int w = c.Bounds.Right - c.Bounds.Left, h = c.Bounds.Bottom - c.Bounds.Top;
            string kind = c.Backend?.Kind ?? "Not supported";
            string details = $"Display {index}  ·  {w} × {h}  ·  {kind}";

            result.Add(new DisplayMonitor(index, c.Bounds, name, details, c.IsPrimary, c.IsInternal, c.Backend, c.Percent));
            index++;
        }
        return result;
    }

    /// <summary>
    /// Cheap fingerprint of the current display setup (which monitors, where, how big).
    /// Used to skip re-detection when a device event didn't actually change the displays.
    /// </summary>
    public static string GetSignature()
    {
        var sb = new System.Text.StringBuilder();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr h, IntPtr _, ref RECT _, IntPtr _) =>
        {
            var mi = new MONITORINFOEX { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<MONITORINFOEX>() };
            if (GetMonitorInfo(h, ref mi))
                sb.Append(mi.szDevice).Append(':').Append(mi.rcMonitor.Left).Append(',').Append(mi.rcMonitor.Top).Append(',')
                  .Append(mi.rcMonitor.Right).Append(',').Append(mi.rcMonitor.Bottom).Append(',').Append(mi.dwFlags).Append(';');
            return true;
        }, IntPtr.Zero);
        foreach (var (gdi, target) in GetDisplayTargets().OrderBy(kv => kv.Key, StringComparer.Ordinal))
            sb.Append(gdi).Append('=').Append(target.Name).Append(';');
        return sb.ToString();
    }

    /// <summary>Maps GDI device names (\\.\DISPLAY1) to EDID friendly names and connection type.</summary>
    private static Dictionary<string, (string? Name, bool IsInternal)> GetDisplayTargets()
    {
        var map = new Dictionary<string, (string?, bool)>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (GetDisplayConfigBufferSizes(QDC_ONLY_ACTIVE_PATHS, out uint pathCount, out uint modeCount) != 0)
                return map;

            var paths = new DISPLAYCONFIG_PATH_INFO[pathCount];
            var modes = new DISPLAYCONFIG_MODE_INFO[modeCount];
            if (QueryDisplayConfig(QDC_ONLY_ACTIVE_PATHS, ref pathCount, paths, ref modeCount, modes, IntPtr.Zero) != 0)
                return map;

            for (int i = 0; i < pathCount; i++)
            {
                var p = paths[i];

                var source = new DISPLAYCONFIG_SOURCE_DEVICE_NAME();
                source.header.type = DISPLAYCONFIG_DEVICE_INFO_GET_SOURCE_NAME;
                source.header.size = (uint)System.Runtime.InteropServices.Marshal.SizeOf<DISPLAYCONFIG_SOURCE_DEVICE_NAME>();
                source.header.adapterId = p.sourceInfo.adapterId;
                source.header.id = p.sourceInfo.id;
                if (DisplayConfigGetDeviceInfo(ref source) != 0) continue;

                var target = new DISPLAYCONFIG_TARGET_DEVICE_NAME();
                target.header.type = DISPLAYCONFIG_DEVICE_INFO_GET_TARGET_NAME;
                target.header.size = (uint)System.Runtime.InteropServices.Marshal.SizeOf<DISPLAYCONFIG_TARGET_DEVICE_NAME>();
                target.header.adapterId = p.targetInfo.adapterId;
                target.header.id = p.targetInfo.id;
                if (DisplayConfigGetDeviceInfo(ref target) != 0) continue;

                uint tech = target.outputTechnology;
                bool isInternal = tech == OUTPUT_TECH_INTERNAL || tech == OUTPUT_TECH_DISPLAYPORT_EMBEDDED || tech == OUTPUT_TECH_UDI_EMBEDDED;
                map.TryAdd(source.viewGdiDeviceName, (target.monitorFriendlyDeviceName, isInternal));
            }
        }
        catch
        {
            // Names are cosmetic; fall back to generic labels.
        }
        return map;
    }
}
