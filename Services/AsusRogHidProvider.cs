using System.Runtime.InteropServices;
using VoltDock.Models;
using VoltDock.Native;
using static VoltDock.Native.HidNative;
using static VoltDock.Native.SetupApiNative;

namespace VoltDock.Services;

/// <summary>
/// Queries ASUS ROG 2.4GHz wireless mice, keyboards, and headsets (VID 0x0B05)
/// via ASUS ROG vendor HID protocol (Command: [0x00, 0x12, 0x07] -> Response: [1]=0x12, [2]=0x07, [5]=percent, [10]=charging).
/// </summary>
public class AsusRogHidProvider : IBatteryProvider
{
    public string ProviderName => "ASUS ROG 2.4G HID";

    private const ushort ASUS_VID = 0x0B05;

    private static readonly Dictionary<ushort, (string Name, DeviceCategory Category)> KnownRogPids = new()
    {
        // Mice
        [0x1A96] = ("ROG Harpe Ace Aim Lab", DeviceCategory.Mouse),
        [0x1A98] = ("ROG Harpe Ace Aim Lab", DeviceCategory.Mouse),
        [0x1B27] = ("ROG Harpe Ace Extreme", DeviceCategory.Mouse),
        [0x1B06] = ("ROG Keris II Ace", DeviceCategory.Mouse),
        [0x1B08] = ("ROG Keris II Ace", DeviceCategory.Mouse),
        [0x195E] = ("ROG Keris Wireless", DeviceCategory.Mouse),
        [0x1A66] = ("ROG Keris Wireless AimPoint", DeviceCategory.Mouse),
        [0x197D] = ("ROG Gladius III Wireless", DeviceCategory.Mouse),
        [0x1A72] = ("ROG Gladius III Wireless AimPoint", DeviceCategory.Mouse),
        [0x1A18] = ("ROG Chakram X", DeviceCategory.Mouse),
        [0x18E5] = ("ROG Chakram Wireless", DeviceCategory.Mouse),
        [0x1979] = ("ROG Spatha X", DeviceCategory.Mouse),
        [0x1906] = ("ROG Pugio II", DeviceCategory.Mouse),
        [0x1AE1] = ("ROG Strix Impact III Wireless", DeviceCategory.Mouse),
        [0x1AC6] = ("ROG Omni Receiver", DeviceCategory.Mouse),
        // Keyboards
        [0x1A83] = ("ROG Azoth Wireless", DeviceCategory.Keyboard),
        [0x1A85] = ("ROG Azoth Wireless", DeviceCategory.Keyboard),
        [0x1B14] = ("ROG Azoth Extreme", DeviceCategory.Keyboard),
        [0x1AA4] = ("ROG Strix Scope II 96 Wireless", DeviceCategory.Keyboard),
        [0x193E] = ("ROG Falchion Wireless", DeviceCategory.Keyboard),
        [0x1B00] = ("ROG Falchion RX Low Profile", DeviceCategory.Keyboard),
        // Headsets
        [0x1A02] = ("ROG Delta S Wireless", DeviceCategory.Headset),
        [0x1AF2] = ("ROG Delta II Wireless", DeviceCategory.Headset),
        [0x1AE8] = ("ROG Pelta Wireless", DeviceCategory.Headset),
        [0x1AD2] = ("ROG Cetra True Wireless SpeedNova", DeviceCategory.Earbuds),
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
                if (!path.Contains("vid_0b05", StringComparison.OrdinalIgnoreCase))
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
                if (!HidD_GetAttributes(handle, ref attrs) || attrs.VendorID != ASUS_VID)
                    continue;

                if (foundPids.Contains(attrs.ProductID))
                    continue;

                if (!TryGetCaps(handle, out var caps) || caps.UsagePage < 0xFF00)
                    continue;

                if (caps.OutputReportByteLength < 16 || caps.InputReportByteLength < 16)
                    continue;

                string? prod = ReadProductString(handle);
                // Skip ASUS motherboard RGB/LED controllers AND wired-only ROG keyboards/peripherals (no battery!)
                if (!string.IsNullOrWhiteSpace(prod) && IsWiredOrNonBatteryAsusDevice(prod))
                {
                    continue;
                }

                string sig = $"PID=0x{attrs.ProductID:X4} UP=0x{caps.UsagePage:X4} In={caps.InputReportByteLength} Out={caps.OutputReportByteLength} Name='{prod}'";
                if (logged.Add(sig))
                    diagnostics.Add($"[ASUS ROG Scan] {sig}");

                DeviceCategory inferredCategory = KnownRogPids.TryGetValue(attrs.ProductID, out var knownCat)
                    ? knownCat.Category
                    : DeviceClassifier.Classify(prod ?? "", "ASUS ROG");

                int? pct = null;
                bool isCharging = false;
                string rawHex = string.Empty;
                string cmdUsed = string.Empty;

                // ASUS ROG Tri-Mode Keyboards (ROG Azoth 0x1A85, Scope II 96, Falchion) use [0x00, 0x12, 0x01]
                // where battery % is at rx[6] and charging flag is at rx[9].
                // ASUS ROG Mice & Headsets use [0x00, 0x12, 0x07] where battery % is at rx[5] and charging is at rx[10].
                if (inferredCategory == DeviceCategory.Keyboard)
                {
                    if (TryQueryRogCommand(handle, caps, subCmd: 0x01, out byte[] rxKbd, out int readKbd))
                    {
                        rawHex = BitConverter.ToString(rxKbd, 0, Math.Min(readKbd, 16));
                        cmdUsed = "0x12/0x01";
                        if (readKbd >= 10 && rxKbd[1] == 0x12 && rxKbd[2] == 0x01 &&
                            rxKbd[6] is >= 1 and <= 100 && rxKbd[9] <= 2)
                        {
                            pct = rxKbd[6];
                            isCharging = rxKbd[9] > 0;
                        }
                        else if (readKbd >= 9 && rxKbd[0] == 0x12 && rxKbd[1] == 0x01 &&
                                 rxKbd[5] is >= 1 and <= 100 && rxKbd[8] <= 2)
                        {
                            pct = rxKbd[5];
                            isCharging = rxKbd[8] > 0;
                        }
                        else
                        {
                            diagnostics.Add($"[ASUS ROG Skip] PID=0x{attrs.ProductID:X4} '{prod}' kbd 0x12/0x01 reply Raw={rawHex}");
                        }
                    }
                }
                else
                {
                    if (TryQueryRogCommand(handle, caps, subCmd: 0x07, out byte[] rx, out int read))
                    {
                        rawHex = BitConverter.ToString(rx, 0, Math.Min(read, 16));
                        cmdUsed = "0x12/0x07";
                        if (read >= 11 && rx[1] == 0x12 && rx[2] == 0x07)
                        {
                            if (rx[3] != 0xFF && rx[4] != 0xFF && rx[5] is >= 2 and <= 100 && rx[10] <= 2)
                            {
                                pct = rx[5];
                                isCharging = rx[10] > 0;
                            }
                            else
                            {
                                diagnostics.Add($"[ASUS ROG Skip] PID=0x{attrs.ProductID:X4} '{prod}' non-battery/wired reply Raw={rawHex}");
                            }
                        }
                        else if (read >= 10 && rx[0] == 0x12 && rx[1] == 0x07)
                        {
                            if (rx[2] != 0xFF && rx[3] != 0xFF && rx[4] is >= 2 and <= 100 && rx[9] <= 2)
                            {
                                pct = rx[4];
                                isCharging = rx[9] > 0;
                            }
                            else
                            {
                                diagnostics.Add($"[ASUS ROG Skip] PID=0x{attrs.ProductID:X4} '{prod}' non-battery/wired reply Raw={rawHex}");
                            }
                        }
                    }
                }

                if (!pct.HasValue) continue;

                foundPids.Add(attrs.ProductID);

                string finalName = !string.IsNullOrWhiteSpace(prod)
                    ? DeviceClassifier.CleanDeviceName(prod)
                    : KnownRogPids.TryGetValue(attrs.ProductID, out var known)
                        ? known.Name
                        : $"ASUS ROG Wireless ({attrs.ProductID:X4})";

                bool isAwake = pct.Value > 0 || isCharging;
                diagnostics.Add($"[ASUS ROG HID] PID=0x{attrs.ProductID:X4} ({cmdUsed}) -> {finalName} | {pct}% (Charging={isCharging}) Raw={rawHex}");

                results.Add(new BatteryReading(
                    Id: $"rog_{attrs.ProductID:X4}",
                    Name: finalName,
                    Vendor: "ASUS ROG",
                    Category: inferredCategory,
                    Protocol: ConnectionProtocol.Lightspeed24G,
                    BatteryPercent: isAwake ? pct.Value : null,
                    IsCharging: isCharging,
                    IsConnected: isAwake,
                    ProviderSource: ProviderName,
                    IsExactPercent: true
                ));
            }
        }
        catch (Exception ex)
        {
            diagnostics.Add($"[ASUS ROG HID] Error: {ex.Message}");
        }

        return results;
    }

    private static bool TryQueryRogCommand(
        Microsoft.Win32.SafeHandles.SafeFileHandle handle,
        HIDP_CAPS caps,
        byte subCmd,
        out byte[] rx,
        out int bytesRead)
    {
        rx = new byte[caps.InputReportByteLength];
        bytesRead = 0;

        HidD_FlushQueue(handle);
        byte[] tx = new byte[caps.OutputReportByteLength];
        tx[0] = 0x00;
        tx[1] = 0x12;
        tx[2] = subCmd;

        if (!WriteOverlapped(handle, tx, timeoutMs: 130))
            return false;

        bytesRead = ReadOverlapped(handle, rx, timeoutMs: 180);
        return bytesRead >= 9;
    }

    private static bool IsWiredOrNonBatteryAsusDevice(string productName)
    {
        string lower = productName.ToLowerInvariant();
        if (lower.Contains("aura") ||
            lower.Contains("led controller") ||
            lower.Contains("motherboard") ||
            lower.Contains("falchion ace hfx") ||
            lower.Contains(" hfx") ||
            lower.Contains("wired") ||
            lower.Contains("balteus") ||
            lower.Contains("throne") ||
            lower.Contains("chakram core") ||
            lower.Contains("strix go core") ||
            lower.Contains("fusion") ||
            lower.Contains("theta") ||
            lower.Contains("claymore"))
            return true;

        // Wired-only ROG keyboards that do not have "wireless" / "azoth" / "nx" wireless receivers
        if (lower.Contains("keyboard") &&
            !lower.Contains("wireless") &&
            !lower.Contains("azoth") &&
            !lower.Contains("scope ii 96") &&
            !lower.Contains("falchion rx") &&
            !lower.Contains("receiver") &&
            !lower.Contains("dongle") &&
            !lower.Contains("omni"))
            return true;

        return false;
    }
}
