using System.Runtime.InteropServices;
using VoltDock.Models;
using VoltDock.Native;
using static VoltDock.Native.HidNative;
using static VoltDock.Native.SetupApiNative;

namespace VoltDock.Services;

/// <summary>
/// Queries Corsair 2.4GHz wireless headsets and Slipstream mice (VID 0x1B1C):
/// - Void / Void Pro / Void Elite / HS70 Wireless (Report 0xC9 0x64 -> 0xCA response)
/// - Slipstream / HS80 / Virtuoso / Dark Core / Sabre / M75 Wireless (0x08 0x02 0x0F query)
/// </summary>
public class CorsairHidProvider : IBatteryProvider
{
    public string ProviderName => "Corsair 2.4G HID";

    private const ushort CORSAIR_VID = 0x1B1C;

    private static readonly Dictionary<ushort, (string Name, DeviceCategory Category)> KnownCorsairPids = new()
    {
        // Headsets
        [0x1B27] = ("Corsair VOID Wireless", DeviceCategory.Headset),
        [0x0A14] = ("Corsair VOID PRO Wireless", DeviceCategory.Headset),
        [0x0A16] = ("Corsair VOID PRO Wireless", DeviceCategory.Headset),
        [0x0A55] = ("Corsair VOID ELITE Wireless", DeviceCategory.Headset),
        [0x0A51] = ("Corsair VOID ELITE Wireless", DeviceCategory.Headset),
        [0x0A38] = ("Corsair HS70 Wireless", DeviceCategory.Headset),
        [0x0A4F] = ("Corsair HS70 PRO Wireless", DeviceCategory.Headset),
        [0x0A6B] = ("Corsair HS80 RGB Wireless", DeviceCategory.Headset),
        [0x0A97] = ("Corsair HS80 MAX Wireless", DeviceCategory.Headset),
        [0x0A42] = ("Corsair VIRTUOSO RGB Wireless", DeviceCategory.Headset),
        [0x0A4A] = ("Corsair VIRTUOSO RGB Wireless SE", DeviceCategory.Headset),
        [0x0A64] = ("Corsair VIRTUOSO RGB Wireless XT", DeviceCategory.Headset),

        // Wireless Mice (Slipstream)
        [0x1B7E] = ("Corsair DARK CORE RGB PRO", DeviceCategory.Mouse),
        [0x1B80] = ("Corsair DARK CORE RGB PRO SE", DeviceCategory.Mouse),
        [0x1B5E] = ("Corsair HARPOON RGB Wireless", DeviceCategory.Mouse),
        [0x1B98] = ("Corsair SABRE RGB PRO Wireless", DeviceCategory.Mouse),
        [0x1B9C] = ("Corsair KATAR PRO Wireless", DeviceCategory.Mouse),
        [0x1BC0] = ("Corsair NIGHTSABRE Wireless", DeviceCategory.Mouse),
        [0x1BDC] = ("Corsair M75 Wireless", DeviceCategory.Mouse),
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
                if (!path.Contains("vid_1b1c", StringComparison.OrdinalIgnoreCase))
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
                if (!HidD_GetAttributes(handle, ref attrs) || attrs.VendorID != CORSAIR_VID)
                    continue;

                if (foundPids.Contains(attrs.ProductID))
                    continue;

                if (!TryGetCaps(handle, out var caps) || caps.UsagePage < 0xFF00)
                    continue;

                if (caps.OutputReportByteLength < 8 || caps.InputReportByteLength < 8)
                    continue;

                string? prod = ReadProductString(handle);
                // IMPORTANT: Skip Corsair PC cooling, RGB hubs, mousepads, wired keyboards, and docks (same VID 0x1B1C!)
                if (!string.IsNullOrWhiteSpace(prod) && IsNonBatteryCorsairDevice(prod))
                {
                    continue;
                }

                string sig = $"PID=0x{attrs.ProductID:X4} UP=0x{caps.UsagePage:X4} In={caps.InputReportByteLength} Out={caps.OutputReportByteLength} Name='{prod}'";
                if (logged.Add(sig))
                    diagnostics.Add($"[Corsair Scan] {sig}");

                int? pct = null;
                bool isCharging = false;
                bool isConnected = false;

                // 1. Try Corsair Void / HS70 command (0xC9 0x64)
                if (!TryQueryVoidLegacy(handle, caps, out pct, out isCharging, out isConnected))
                {
                    // 2. Try Corsair Slipstream / iCUE v2 command (0x08 0x02 0x0F)
                    TryQuerySlipstream(handle, caps, out pct, out isCharging, out isConnected);
                }

                if (!pct.HasValue && !isConnected)
                    continue;

                foundPids.Add(attrs.ProductID);

                string finalName = !string.IsNullOrWhiteSpace(prod)
                    ? DeviceClassifier.CleanDeviceName(prod)
                    : KnownCorsairPids.TryGetValue(attrs.ProductID, out var known)
                        ? known.Name
                        : $"Corsair Wireless ({attrs.ProductID:X4})";

                DeviceCategory category = KnownCorsairPids.TryGetValue(attrs.ProductID, out var knownCat)
                    ? knownCat.Category
                    : DeviceClassifier.Classify(finalName, "Corsair");

                diagnostics.Add($"[Corsair HID] PID=0x{attrs.ProductID:X4} -> {finalName} | Conn={isConnected} | {pct?.ToString() ?? "-"}% (Charging={isCharging})");

                results.Add(new BatteryReading(
                    Id: $"corsair_{attrs.ProductID:X4}",
                    Name: finalName,
                    Vendor: "Corsair",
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
            diagnostics.Add($"[Corsair HID] Error: {ex.Message}");
        }

        return results;
    }

    private static bool TryQueryVoidLegacy(Microsoft.Win32.SafeHandles.SafeFileHandle handle, HIDP_CAPS caps, out int? pct, out bool isCharging, out bool isConnected)
    {
        pct = null;
        isCharging = false;
        isConnected = false;

        HidD_FlushQueue(handle);
        byte[] tx = new byte[caps.OutputReportByteLength];
        tx[0] = 0xC9;
        tx[1] = 0x64;

        if (!WriteOverlapped(handle, tx, timeoutMs: 120))
            return false;

        byte[] rx = new byte[caps.InputReportByteLength];
        int read = ReadOverlapped(handle, rx, timeoutMs: 180);
        if (read < 5) return false;

        // Corsair Void battery reply starts with Report ID 0xCA (or [1]==0xCA)
        int off = rx[0] == 0xCA ? 0 : (rx[1] == 0xCA ? 1 : -1);
        if (off < 0 || off + 4 >= read) return false;

        byte status = rx[off + 4];
        byte rawBatt = rx[off + 2];

        // Status 0x00 = disconnected, 0x01 = normal, 0x02 = low, 0x04/0x05 = charging
        if (status == 0x00)
        {
            isConnected = false;
            return true;
        }

        isConnected = true;
        isCharging = (rawBatt & 0x80) != 0 || status is 0x04 or 0x05;
        int level = rawBatt & 0x7F;
        if (level <= 100)
        {
            pct = level;
            return true;
        }

        return false;
    }

    private static bool TryQuerySlipstream(Microsoft.Win32.SafeHandles.SafeFileHandle handle, HIDP_CAPS caps, out int? pct, out bool isCharging, out bool isConnected)
    {
        pct = null;
        isCharging = false;
        isConnected = false;

        HidD_FlushQueue(handle);
        byte[] tx = new byte[caps.OutputReportByteLength];
        tx[0] = 0x00;
        tx[1] = 0x08; // Slipstream target device 0
        tx[2] = 0x02; // Read property
        tx[3] = 0x0F; // Battery level (0..1000)

        if (!WriteOverlapped(handle, tx, timeoutMs: 120))
            return false;

        byte[] rx = new byte[caps.InputReportByteLength];
        int read = ReadOverlapped(handle, rx, timeoutMs: 180);
        if (read < 7) return false;

        int off = rx[1] == 0x08 && rx[2] == 0x02 ? 1 : (rx[0] == 0x08 && rx[1] == 0x02 ? 0 : -1);
        if (off < 0 || off + 5 >= read) return false;

        // Error byte at off+2 == 0x00 means success; value at off+3..off+4 (little-endian 0..1000)
        if (rx[off + 2] != 0x00) return false;

        int permille = rx[off + 3] | (rx[off + 4] << 8);
        if (permille is >= 1 and <= 1000)
        {
            isConnected = true;
            pct = Math.Clamp((int)Math.Round(permille / 10.0), 1, 100);
            return true;
        }

        return false;
    }

    private static bool IsNonBatteryCorsairDevice(string productName)
    {
        string lower = productName.ToLowerInvariant();
        if (lower.Contains("commander") || lower.Contains("lighting node") || lower.Contains("icue link") ||
            lower.Contains("hydro") || lower.Contains("capellix") || lower.Contains("h100") ||
            lower.Contains("h115") || lower.Contains("h150") || lower.Contains("h170") ||
            lower.Contains("mm700") || lower.Contains("mm800") || lower.Contains("st100") ||
            lower.Contains("nexus") || lower.Contains("psu") || lower.Contains("rm1000") ||
            lower.Contains("hx1000") || lower.Contains("ax1600") || lower.Contains("wired"))
            return true;

        if ((lower.Contains("k55") || lower.Contains("k60") || lower.Contains("k65") ||
             lower.Contains("k70") || lower.Contains("k95") || lower.Contains("k100") ||
             lower.Contains("strafe")) && !lower.Contains("wireless"))
            return true;

        return false;
    }
}
