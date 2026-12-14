using System.Runtime.InteropServices;
using VoltDock.Models;
using VoltDock.Native;
using static VoltDock.Native.HidNative;
using static VoltDock.Native.SetupApiNative;

namespace VoltDock.Services;

/// <summary>
/// Queries HyperX 2.4GHz wireless headsets &amp; mice (VID 0x03F0 HP-HyperX &amp; VID 0x0951 Kingston-HyperX):
/// - Cloud III Wireless, Cloud Alpha Wireless, Cloud II Wireless (HP 0x03F0)
/// - Cloud Core Wireless, Cloud Flight / Flight S / Stinger Wireless (Kingston 0x0951)
/// </summary>
public class HyperXHidProvider : IBatteryProvider
{
    public string ProviderName => "HyperX 2.4G HID";

    private const ushort HP_HYPERX_VID = 0x03F0;
    private const ushort KINGSTON_HYPERX_VID = 0x0951;

    private static readonly Dictionary<(ushort Vid, ushort Pid), (string Name, DeviceCategory Category)> KnownHyperXPids = new()
    {
        // HP-era HyperX (0x03F0)
        [(0x03F0, 0x098D)] = ("HyperX Cloud Alpha Wireless", DeviceCategory.Headset),
        [(0x03F0, 0x05B7)] = ("HyperX Cloud III Wireless", DeviceCategory.Headset),
        [(0x03F0, 0x0B92)] = ("HyperX Cloud III Wireless", DeviceCategory.Headset),
        [(0x03F0, 0x018B)] = ("HyperX Cloud II Wireless", DeviceCategory.Headset),
        [(0x03F0, 0x0696)] = ("HyperX Cloud II Core Wireless", DeviceCategory.Headset),
        [(0x03F0, 0x028C)] = ("HyperX Cloud Stinger 2 Wireless", DeviceCategory.Headset),
        [(0x03F0, 0x0F8F)] = ("HyperX Pulsefire Haste 2 Wireless", DeviceCategory.Mouse),

        // Kingston-era HyperX (0x0951)
        [(0x0951, 0x1718)] = ("HyperX Cloud II Wireless", DeviceCategory.Headset),
        [(0x0951, 0x16C4)] = ("HyperX Cloud Flight Wireless", DeviceCategory.Headset),
        [(0x0951, 0x16EA)] = ("HyperX Cloud Flight S", DeviceCategory.Headset),
        [(0x0951, 0x173F)] = ("HyperX Cloud Core Wireless", DeviceCategory.Headset),
        [(0x0951, 0x1727)] = ("HyperX Cloud Stinger Core Wireless", DeviceCategory.Headset),
    };

    public IReadOnlyList<BatteryReading> QueryDevices(List<string> diagnostics)
    {
        var results = new List<BatteryReading>();
        var foundKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var logged = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        try
        {
            var hidInterfaces = EnumerateDeviceInterfaces(GUID_DEVINTERFACE_HID);
            foreach (var (path, _) in hidInterfaces)
            {
                bool isHp = path.Contains("vid_03f0", StringComparison.OrdinalIgnoreCase);
                bool isKingston = path.Contains("vid_0951", StringComparison.OrdinalIgnoreCase);
                if (!isHp && !isKingston) continue;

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
                if (!HidD_GetAttributes(handle, ref attrs))
                    continue;
                if (attrs.VendorID != HP_HYPERX_VID && attrs.VendorID != KINGSTON_HYPERX_VID)
                    continue;

                string? prod = ReadProductString(handle);
                bool knownPid = KnownHyperXPids.TryGetValue((attrs.VendorID, attrs.ProductID), out var spec);

                // For HP VID 0x03F0, filter strictly to HyperX peripherals so we don't touch unrelated HP laptops/printers!
                if (attrs.VendorID == HP_HYPERX_VID && !knownPid &&
                    (string.IsNullOrWhiteSpace(prod) ||
                     (!prod.Contains("HyperX", StringComparison.OrdinalIgnoreCase) &&
                      !prod.Contains("Cloud", StringComparison.OrdinalIgnoreCase) &&
                      !prod.Contains("Pulsefire", StringComparison.OrdinalIgnoreCase))))
                {
                    continue;
                }

                // Skip wired-only HyperX keyboards, microphones, and wired mice
                if (!string.IsNullOrWhiteSpace(prod) &&
                    (prod.Contains("Alloy", StringComparison.OrdinalIgnoreCase) ||
                     prod.Contains("QuadCast", StringComparison.OrdinalIgnoreCase) ||
                     prod.Contains("SoloCast", StringComparison.OrdinalIgnoreCase) ||
                     prod.Contains("DuoCast", StringComparison.OrdinalIgnoreCase) ||
                     prod.Contains("Pulsefire Surge", StringComparison.OrdinalIgnoreCase) ||
                     prod.Contains("Pulsefire FPS", StringComparison.OrdinalIgnoreCase) ||
                     prod.Contains("Wired", StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }

                string key = $"{attrs.VendorID:X4}_{attrs.ProductID:X4}";
                if (foundKeys.Contains(key)) continue;

                if (!TryGetCaps(handle, out var caps) || caps.UsagePage < 0xFF00)
                    continue;
                if (caps.OutputReportByteLength < 8 || caps.InputReportByteLength < 8)
                    continue;

                string sig = $"VID=0x{attrs.VendorID:X4} PID=0x{attrs.ProductID:X4} UP=0x{caps.UsagePage:X4} In={caps.InputReportByteLength} Out={caps.OutputReportByteLength} Name='{prod}'";
                if (logged.Add(sig))
                    diagnostics.Add($"[HyperX Scan] {sig}");

                int? pct = null;
                bool isCharging = false;
                bool isConnected = false;

                if (!TryQueryHpModern(handle, caps, out pct, out isCharging, out isConnected))
                {
                    TryQueryAlphaOrLegacy(handle, caps, out pct, out isCharging, out isConnected);
                }

                if (!pct.HasValue && !isConnected)
                    continue;

                foundKeys.Add(key);

                string finalName = !string.IsNullOrWhiteSpace(prod)
                    ? DeviceClassifier.CleanDeviceName(prod)
                    : knownPid ? spec.Name : $"HyperX Wireless ({attrs.ProductID:X4})";

                DeviceCategory category = knownPid
                    ? spec.Category
                    : DeviceClassifier.Classify(finalName, "HyperX");

                diagnostics.Add($"[HyperX HID] {key} -> {finalName} | Conn={isConnected} | {pct?.ToString() ?? "-"}% (Charging={isCharging})");

                results.Add(new BatteryReading(
                    Id: $"hyperx_{key}",
                    Name: finalName,
                    Vendor: "HyperX",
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
            diagnostics.Add($"[HyperX HID] Error: {ex.Message}");
        }

        return results;
    }

    private static bool TryQueryHpModern(Microsoft.Win32.SafeHandles.SafeFileHandle handle, HIDP_CAPS caps, out int? pct, out bool isCharging, out bool isConnected)
    {
        pct = null;
        isCharging = false;
        isConnected = false;

        HidD_FlushQueue(handle);
        byte[] tx = new byte[caps.OutputReportByteLength];
        // HP Cloud III / modern HyperX battery command: 0x0C 0x02 0x03 0x01 0x00 0x06
        tx[0] = 0x0C;
        tx[1] = 0x02;
        tx[2] = 0x03;
        tx[3] = 0x01;
        tx[4] = 0x00;
        tx[5] = 0x06;

        if (!WriteOverlapped(handle, tx, timeoutMs: 120))
            return false;

        byte[] rx = new byte[caps.InputReportByteLength];
        int read = ReadOverlapped(handle, rx, timeoutMs: 180);
        if (read < 8) return false;

        if (rx[0] == 0x0C && rx[6] is >= 1 and <= 100)
        {
            isConnected = true;
            pct = rx[6];
            isCharging = read > 9 && rx[9] == 0x01;
            return true;
        }

        return false;
    }

    private static bool TryQueryAlphaOrLegacy(Microsoft.Win32.SafeHandles.SafeFileHandle handle, HIDP_CAPS caps, out int? pct, out bool isCharging, out bool isConnected)
    {
        pct = null;
        isCharging = false;
        isConnected = false;

        HidD_FlushQueue(handle);
        byte[] tx = new byte[caps.OutputReportByteLength];
        // Cloud Alpha Wireless / Cloud II Wireless battery query: 0x21 0xBB 0x0B
        tx[0] = 0x21;
        tx[1] = 0xBB;
        tx[2] = 0x0B;

        if (!WriteOverlapped(handle, tx, timeoutMs: 120))
            return false;

        byte[] rx = new byte[caps.InputReportByteLength];
        int read = ReadOverlapped(handle, rx, timeoutMs: 180);
        if (read < 6) return false;

        if (rx[0] == 0x21 && rx[1] == 0xBB)
        {
            // Cloud Alpha returns direct percent at byte 3 (0-100); charging indicator at byte 4
            if (rx[3] is >= 1 and <= 100)
            {
                isConnected = true;
                pct = rx[3];
                isCharging = rx[4] == 0x01 || rx[4] == 0x05;
                return true;
            }
        }

        return false;
    }
}
