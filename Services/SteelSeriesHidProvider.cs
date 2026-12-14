using System.Runtime.InteropServices;
using VoltDock.Models;
using VoltDock.Native;
using static VoltDock.Native.HidNative;
using static VoltDock.Native.SetupApiNative;

namespace VoltDock.Services;

/// <summary>
/// Queries SteelSeries 2.4GHz wireless headsets and mice (VID 0x1038):
/// - Arctis Nova 7 / 7P / 7X / Nova 5 / Nova Pro Wireless (0x00, 0xB0 status frame)
/// - Arctis 7 / 7+ / 9 / Pro Wireless (0x06, 0x18 status frame)
/// - Aerox 3 / 5 / 9 Wireless &amp; Prime Wireless mice (0x00, 0xD2 / 0x92)
/// </summary>
public class SteelSeriesHidProvider : IBatteryProvider
{
    public string ProviderName => "SteelSeries 2.4G HID";

    private const ushort STEELSERIES_VID = 0x1038;

    private enum SsProto { NovaB0, LegacyArctis, MouseD2 }

    private static readonly Dictionary<ushort, (string Name, DeviceCategory Category, SsProto Proto)> KnownSteelSeriesPids = new()
    {
        // Nova series headsets
        [0x2202] = ("SteelSeries Arctis Nova 7", DeviceCategory.Headset, SsProto.NovaB0),
        [0x2206] = ("SteelSeries Arctis Nova 7X", DeviceCategory.Headset, SsProto.NovaB0),
        [0x220A] = ("SteelSeries Arctis Nova 7P", DeviceCategory.Headset, SsProto.NovaB0),
        [0x2232] = ("SteelSeries Arctis Nova 5", DeviceCategory.Headset, SsProto.NovaB0),
        [0x2236] = ("SteelSeries Arctis Nova 5X", DeviceCategory.Headset, SsProto.NovaB0),
        [0x223A] = ("SteelSeries Arctis Nova 5P", DeviceCategory.Headset, SsProto.NovaB0),
        [0x12E0] = ("SteelSeries Arctis Nova Pro Wireless", DeviceCategory.Headset, SsProto.NovaB0),
        [0x12E5] = ("SteelSeries Arctis Nova Pro Wireless X", DeviceCategory.Headset, SsProto.NovaB0),
        [0x220E] = ("SteelSeries Arctis 7+", DeviceCategory.Headset, SsProto.NovaB0),
        [0x2212] = ("SteelSeries Arctis 7P+", DeviceCategory.Headset, SsProto.NovaB0),
        [0x2216] = ("SteelSeries Arctis 7X+", DeviceCategory.Headset, SsProto.NovaB0),

        // Legacy Arctis headsets
        [0x1260] = ("SteelSeries Arctis 7", DeviceCategory.Headset, SsProto.LegacyArctis),
        [0x12AD] = ("SteelSeries Arctis 7 (2019)", DeviceCategory.Headset, SsProto.LegacyArctis),
        [0x12C2] = ("SteelSeries Arctis 9", DeviceCategory.Headset, SsProto.LegacyArctis),
        [0x1290] = ("SteelSeries Arctis Pro Wireless", DeviceCategory.Headset, SsProto.LegacyArctis),
        [0x12B3] = ("SteelSeries Arctis 1 Wireless", DeviceCategory.Headset, SsProto.LegacyArctis),

        // Wireless Mice
        [0x1838] = ("SteelSeries Aerox 3 Wireless", DeviceCategory.Mouse, SsProto.MouseD2),
        [0x183A] = ("SteelSeries Aerox 3 Wireless", DeviceCategory.Mouse, SsProto.MouseD2),
        [0x1852] = ("SteelSeries Aerox 5 Wireless", DeviceCategory.Mouse, SsProto.MouseD2),
        [0x1854] = ("SteelSeries Aerox 5 Wireless", DeviceCategory.Mouse, SsProto.MouseD2),
        [0x1858] = ("SteelSeries Aerox 9 Wireless", DeviceCategory.Mouse, SsProto.MouseD2),
        [0x1840] = ("SteelSeries Prime Wireless", DeviceCategory.Mouse, SsProto.MouseD2),
        [0x1830] = ("SteelSeries Rival 3 Wireless", DeviceCategory.Mouse, SsProto.MouseD2),
    };

    public IReadOnlyList<BatteryReading> QueryDevices(List<string> diagnostics)
    {
        var results = new List<BatteryReading>();
        var foundPids = new HashSet<ushort>();
        var logged = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        try
        {
            var hidInterfaces = EnumerateDeviceInterfaces(GUID_DEVINTERFACE_HID);
            foreach (var (path, _) in hidInterfaces)
            {
                if (!path.Contains("vid_1038", StringComparison.OrdinalIgnoreCase))
                    continue;

                using var handle = CreateFile(
                    path,
                    GENERIC_READ | GENERIC_WRITE,
                    FILE_SHARE_READ | FILE_SHARE_WRITE,
                    IntPtr.Zero,
                    OPEN_EXISTING,
                    FILE_FLAG_OVERLAPPED,
                    IntPtr.Zero);

                if (handle.IsInvalid) continue;

                var attrs = new HIDD_ATTRIBUTES { Size = Marshal.SizeOf<HIDD_ATTRIBUTES>() };
                if (!HidD_GetAttributes(handle, ref attrs) || attrs.VendorID != STEELSERIES_VID)
                    continue;

                if (foundPids.Contains(attrs.ProductID))
                    continue;

                if (!TryGetCaps(handle, out var caps) || caps.UsagePage < 0xFF00)
                    continue;

                if (caps.OutputReportByteLength < 8 || caps.InputReportByteLength < 8)
                    continue;

                string? prod = ReadProductString(handle);
                // Skip wired SteelSeries keyboards, mousepads, mics, speakers
                if (!string.IsNullOrWhiteSpace(prod) &&
                    (prod.Contains("Apex", StringComparison.OrdinalIgnoreCase) ||
                     prod.Contains("QcK", StringComparison.OrdinalIgnoreCase) ||
                     prod.Contains("Arena", StringComparison.OrdinalIgnoreCase) ||
                     prod.Contains("Alias", StringComparison.OrdinalIgnoreCase) ||
                     prod.Contains("Wired", StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }

                string sig = $"PID=0x{attrs.ProductID:X4} UP=0x{caps.UsagePage:X4} In={caps.InputReportByteLength} Out={caps.OutputReportByteLength} Name='{prod}'";
                if (logged.Add(sig))
                    diagnostics.Add($"[SteelSeries Scan] {sig}");

                KnownSteelSeriesPids.TryGetValue(attrs.ProductID, out var spec);
                SsProto[] protosToTry = spec.Name != null
                    ? new[] { spec.Proto }
                    : new[] { SsProto.NovaB0, SsProto.LegacyArctis, SsProto.MouseD2 };

                int? pct = null;
                bool isCharging = false;
                bool isConnected = false;

                foreach (var proto in protosToTry)
                {
                    if (proto == SsProto.NovaB0 && TryQueryNovaB0(handle, caps, out pct, out isCharging, out isConnected))
                        break;
                    if (proto == SsProto.LegacyArctis && TryQueryLegacyArctis(handle, caps, out pct, out isCharging, out isConnected))
                        break;
                    if (proto == SsProto.MouseD2 && TryQueryMouseD2(handle, caps, out pct, out isCharging, out isConnected))
                        break;
                }

                if (!pct.HasValue && !isConnected)
                    continue;

                foundPids.Add(attrs.ProductID);

                string finalName = !string.IsNullOrWhiteSpace(prod)
                    ? DeviceClassifier.CleanDeviceName(prod)
                    : spec.Name ?? $"SteelSeries Wireless ({attrs.ProductID:X4})";

                DeviceCategory category = spec.Name != null
                    ? spec.Category
                    : DeviceClassifier.Classify(finalName, "SteelSeries");

                diagnostics.Add($"[SteelSeries HID] PID=0x{attrs.ProductID:X4} -> {finalName} | Conn={isConnected} | {pct?.ToString() ?? "-"}% (Charging={isCharging})");

                results.Add(new BatteryReading(
                    Id: $"ss_{attrs.ProductID:X4}",
                    Name: finalName,
                    Vendor: "SteelSeries",
                    Category: category,
                    Protocol: ConnectionProtocol.Lightspeed24G,
                    BatteryPercent: isConnected ? pct : null,
                    IsCharging: isConnected && isCharging,
                    IsConnected: isConnected,
                    ProviderSource: ProviderName,
                    IsExactPercent: true
                ));
            }
        }
        catch (Exception ex)
        {
            diagnostics.Add($"[SteelSeries HID] Error: {ex.Message}");
        }

        return results;
    }

    private static bool TryQueryNovaB0(Microsoft.Win32.SafeHandles.SafeFileHandle handle, HIDP_CAPS caps, out int? pct, out bool isCharging, out bool isConnected)
    {
        pct = null;
        isCharging = false;
        isConnected = false;

        HidD_FlushQueue(handle);
        byte[] tx = new byte[caps.OutputReportByteLength];
        tx[0] = 0x00;
        tx[1] = 0xB0;

        if (!WriteOverlapped(handle, tx, timeoutMs: 120))
            return false;

        byte[] rx = new byte[caps.InputReportByteLength];
        int read = ReadOverlapped(handle, rx, timeoutMs: 180);
        if (read < 5) return false;

        int off = rx[0] == 0xB0 ? 0 : (rx[1] == 0xB0 ? 1 : -1);
        if (off < 0 || off + 3 >= read) return false;

        byte connStatus = rx[off + 1];
        byte rawLevel = rx[off + 2];
        byte chargeByte = rx[off + 3];

        // Nova headsets: connStatus 0x03 or 0x01 = connected; rawLevel is either 0..4 steps or 0..100%
        isConnected = connStatus != 0x00;
        if (!isConnected) return true;

        if (rawLevel <= 4)
            pct = Math.Clamp(rawLevel * 25, 5, 100);
        else if (rawLevel <= 100)
            pct = rawLevel;

        isCharging = chargeByte == 0x01;
        return pct.HasValue;
    }

    private static bool TryQueryLegacyArctis(Microsoft.Win32.SafeHandles.SafeFileHandle handle, HIDP_CAPS caps, out int? pct, out bool isCharging, out bool isConnected)
    {
        pct = null;
        isCharging = false;
        isConnected = false;

        HidD_FlushQueue(handle);
        byte[] tx = new byte[caps.OutputReportByteLength];
        tx[0] = 0x06;
        tx[1] = 0x18;

        if (!WriteOverlapped(handle, tx, timeoutMs: 120))
            return false;

        byte[] rx = new byte[caps.InputReportByteLength];
        int read = ReadOverlapped(handle, rx, timeoutMs: 180);
        if (read < 4) return false;

        if (rx[0] == 0x06 && rx[1] == 0x18 && rx[2] <= 100)
        {
            isConnected = rx[2] > 0;
            pct = rx[2];
            isCharging = read > 3 && rx[3] == 0x01;
            return true;
        }

        return false;
    }

    private static bool TryQueryMouseD2(Microsoft.Win32.SafeHandles.SafeFileHandle handle, HIDP_CAPS caps, out int? pct, out bool isCharging, out bool isConnected)
    {
        pct = null;
        isCharging = false;
        isConnected = false;

        HidD_FlushQueue(handle);
        byte[] tx = new byte[caps.OutputReportByteLength];
        tx[0] = 0x00;
        tx[1] = 0xD2;

        if (!WriteOverlapped(handle, tx, timeoutMs: 120))
            return false;

        byte[] rx = new byte[caps.InputReportByteLength];
        int read = ReadOverlapped(handle, rx, timeoutMs: 180);
        if (read < 4) return false;

        int off = rx[0] == 0xD2 ? 0 : (rx[1] == 0xD2 ? 1 : -1);
        if (off < 0 || off + 2 >= read) return false;

        byte val = rx[off + 1];
        isCharging = (val & 0x80) != 0;
        int level = val & 0x7F;
        if (level is >= 1 and <= 100)
        {
            isConnected = true;
            pct = level;
            return true;
        }

        return false;
    }
}
