using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using VoltDock.Models;
using VoltDock.Native;
using static VoltDock.Native.HidNative;
using static VoltDock.Native.SetupApiNative;

namespace VoltDock.Services;

/// <summary>
/// Queries Razer wireless mice, headsets, keyboards, and HyperPolling dongles (VID 0x1532)
/// via Razer's 90-byte HID Feature Report protocol (Class 0x07, Cmd 0x80 Battery, Cmd 0x84 Charging).
/// </summary>
public class RazerHidProvider : IBatteryProvider
{
    public string ProviderName => "Razer HyperSpeed HID";

    private const ushort RAZER_VID = 0x1532;

    private record RazerDeviceSpec(string Name, DeviceCategory Category, byte PreferredTxId);

    // Comprehensive map of Razer wireless peripherals & dongles (PID -> Spec)
    private static readonly Dictionary<ushort, RazerDeviceSpec> KnownRazerPids = new()
    {
        // Viper Series
        [0x007A] = new("Razer Viper Ultimate", DeviceCategory.Mouse, 0x3F),
        [0x007B] = new("Razer Viper Ultimate", DeviceCategory.Mouse, 0x3F),
        [0x00A5] = new("Razer Viper V2 Pro", DeviceCategory.Mouse, 0x1F),
        [0x00A6] = new("Razer Viper V2 Pro", DeviceCategory.Mouse, 0x1F),
        [0x00B8] = new("Razer Viper V3 HyperSpeed", DeviceCategory.Mouse, 0x1F),
        [0x00C0] = new("Razer Viper V3 Pro", DeviceCategory.Mouse, 0x1F),
        [0x00C1] = new("Razer Viper V3 Pro", DeviceCategory.Mouse, 0x1F),
        [0x00C2] = new("Razer Viper V4 Pro", DeviceCategory.Mouse, 0x1F),
        [0x00C3] = new("Razer Viper V4 Pro", DeviceCategory.Mouse, 0x1F),
        [0x00E5] = new("Razer Viper V4 Pro", DeviceCategory.Mouse, 0x1F),
        [0x00E6] = new("Razer Viper V4 Pro", DeviceCategory.Mouse, 0x1F),
        [0x00B3] = new("Razer HyperPolling Wireless Dongle", DeviceCategory.Mouse, 0x1F),
        [0x00AF] = new("Razer Cobra Pro", DeviceCategory.Mouse, 0x1F),
        [0x00B0] = new("Razer Cobra Pro", DeviceCategory.Mouse, 0x1F),

        // DeathAdder Series
        [0x007C] = new("Razer DeathAdder V2 Pro", DeviceCategory.Mouse, 0x3F),
        [0x007D] = new("Razer DeathAdder V2 Pro", DeviceCategory.Mouse, 0x3F),
        [0x009C] = new("Razer DeathAdder V2 X HyperSpeed", DeviceCategory.Mouse, 0x1F),
        [0x00B6] = new("Razer DeathAdder V3 Pro", DeviceCategory.Mouse, 0x1F),
        [0x00B7] = new("Razer DeathAdder V3 Pro", DeviceCategory.Mouse, 0x1F),
        [0x00C4] = new("Razer DeathAdder V3 HyperSpeed", DeviceCategory.Mouse, 0x1F),
        [0x00C5] = new("Razer DeathAdder V3 HyperSpeed", DeviceCategory.Mouse, 0x1F),

        // Basilisk / Naga / Orochi / Pro Click
        [0x0086] = new("Razer Basilisk Ultimate", DeviceCategory.Mouse, 0x3F),
        [0x0088] = new("Razer Basilisk Ultimate", DeviceCategory.Mouse, 0x3F),
        [0x00AA] = new("Razer Basilisk V3 Pro", DeviceCategory.Mouse, 0x1F),
        [0x00AB] = new("Razer Basilisk V3 Pro", DeviceCategory.Mouse, 0x1F),
        [0x00AC] = new("Razer Basilisk V3 X HyperSpeed", DeviceCategory.Mouse, 0x1F),
        [0x0094] = new("Razer Orochi V2", DeviceCategory.Mouse, 0x1F),
        [0x008F] = new("Razer Naga Pro", DeviceCategory.Mouse, 0x1F),
        [0x0090] = new("Razer Naga Pro", DeviceCategory.Mouse, 0x1F),
        [0x00A7] = new("Razer Naga V2 Pro", DeviceCategory.Mouse, 0x1F),
        [0x00A8] = new("Razer Naga V2 Pro", DeviceCategory.Mouse, 0x1F),
        [0x0077] = new("Razer Pro Click", DeviceCategory.Mouse, 0x1F),
        [0x009A] = new("Razer Pro Click Mini", DeviceCategory.Mouse, 0x1F),

        // Headsets
        [0x0528] = new("Razer BlackShark V2 Pro", DeviceCategory.Headset, 0x1F),
        [0x0555] = new("Razer BlackShark V2 Pro (2023)", DeviceCategory.Headset, 0x1F),
        [0x0532] = new("Razer Barracuda X", DeviceCategory.Headset, 0x1F),
        [0x0540] = new("Razer Barracuda Pro", DeviceCategory.Headset, 0x1F),
        [0x0546] = new("Razer Barracuda", DeviceCategory.Headset, 0x1F),
        [0x0536] = new("Razer Kraken V3 Pro", DeviceCategory.Headset, 0x1F),

        // Keyboards
        [0x0258] = new("Razer BlackWidow V3 Pro", DeviceCategory.Keyboard, 0x1F),
        [0x025A] = new("Razer BlackWidow V3 Pro", DeviceCategory.Keyboard, 0x1F),
        [0x0271] = new("Razer BlackWidow V3 Mini HyperSpeed", DeviceCategory.Keyboard, 0x1F),
        [0x0290] = new("Razer DeathStalker V2 Pro", DeviceCategory.Keyboard, 0x1F),
        [0x0292] = new("Razer DeathStalker V2 Pro TKL", DeviceCategory.Keyboard, 0x1F),
    };

    public IReadOnlyList<BatteryReading> QueryDevices(List<string> diagnostics)
    {
        var results = new List<BatteryReading>();
        var probedPids = new HashSet<ushort>();

        try
        {
            var hidInterfaces = EnumerateDeviceInterfaces(GUID_DEVINTERFACE_HID);
            foreach (var (path, _) in hidInterfaces)
            {
                if (!path.Contains("vid_1532", StringComparison.OrdinalIgnoreCase))
                    continue;

                // IMPORTANT: On Windows, primary mouse HID collections (MI_00 — used by Razer Viper V3 Pro 0x00C1,
                // DeathAdder V3 Pro 0x00B7, Viper V2 Pro 0x00A6) are locked against GENERIC_READ|GENERIC_WRITE
                // by mouclass, but HidD_SetFeature / HidD_GetFeature work cleanly with dwDesiredAccess = 0!
                var handle = CreateFile(
                    path,
                    0,
                    FILE_SHARE_READ | FILE_SHARE_WRITE,
                    IntPtr.Zero,
                    OPEN_EXISTING,
                    0,
                    IntPtr.Zero);

                if (handle.IsInvalid)
                {
                    handle.Dispose();
                    handle = CreateFile(
                        path,
                        GENERIC_READ | GENERIC_WRITE,
                        FILE_SHARE_READ | FILE_SHARE_WRITE,
                        IntPtr.Zero,
                        OPEN_EXISTING,
                        0,
                        IntPtr.Zero);
                }

                using (handle)
                {
                if (handle.IsInvalid) continue;

                var attrs = new HIDD_ATTRIBUTES { Size = Marshal.SizeOf<HIDD_ATTRIBUTES>() };
                if (!HidD_GetAttributes(handle, ref attrs) || attrs.VendorID != RAZER_VID)
                    continue;

                if (!TryGetCaps(handle, out var caps))
                    continue;

                // Razer protocol requires a 91-byte Feature Report (Report ID 0x00 + 90-byte payload)
                if (caps.FeatureReportByteLength != 91)
                    continue;

                if (probedPids.Contains(attrs.ProductID))
                    continue;

                string? productStr = ReadProductString(handle);
                // Skip non-battery Razer accessories & wired-only peripherals (pads, stands, speakers, wired keyboards)
                if (!string.IsNullOrWhiteSpace(productStr) && IsNonBatteryRazerDevice(productStr))
                    continue;

                KnownRazerPids.TryGetValue(attrs.ProductID, out var spec);
                byte[] txCandidates = spec != null
                    ? new[] { spec.PreferredTxId, (byte)0x1F, (byte)0x3F, (byte)0xFF }.Distinct().ToArray()
                    : new byte[] { 0x1F, 0x3F, 0xFF };

                int? batteryPercent = null;
                bool isCharging = false;
                byte? workingTxId = null;

                foreach (byte txId in txCandidates)
                {
                    if (TrySendRazerCommand(handle, txId, cmdClass: 0x07, cmdId: 0x80, out byte[] resp))
                    {
                        byte rawLevel = resp[10]; // Data byte 1 (0..255)
                        int pct = Math.Clamp((int)Math.Round(rawLevel * 100.0 / 255.0), 0, 100);
                        batteryPercent = pct;
                        workingTxId = txId;
                        break;
                    }
                }

                if (!batteryPercent.HasValue || !workingTxId.HasValue)
                    continue;

                // Verify device also answers 0x07/0x84 (Get Charging Status) with valid boolean (0 or 1);
                // wired-only Razer devices that lack a battery won't return a valid charging flag.
                bool validChargingReply = TrySendRazerCommand(handle, workingTxId.Value, cmdClass: 0x07, cmdId: 0x84, out byte[] chgResp)
                                          && chgResp[10] <= 1;
                if (!validChargingReply && spec == null)
                    continue;

                isCharging = validChargingReply && chgResp[10] == 1;
                probedPids.Add(attrs.ProductID);

                // Read-only polling rate query (never modifies Synapse settings)
                int? pollingHz = QueryRazerPollingRate(handle, workingTxId.Value, diagnostics);
                string finalName = !string.IsNullOrWhiteSpace(productStr) &&
                                   !productStr.Contains("HyperPolling", StringComparison.OrdinalIgnoreCase)
                    ? DeviceClassifier.CleanDeviceName(productStr)
                    : spec?.Name ?? (!string.IsNullOrWhiteSpace(productStr) ? productStr : $"Razer Wireless ({attrs.ProductID:X4})");

                DeviceCategory category = spec?.Category ?? DeviceClassifier.Classify(finalName, "Razer");

                // If battery reports 0 and not charging, mouse is likely in deep sleep on its dongle -> mark connected only if > 0 or charging
                bool isAwake = batteryPercent.Value > 0 || isCharging;

                diagnostics.Add($"[Razer HID] PID=0x{attrs.ProductID:X4} tx=0x{workingTxId.Value:X2} -> {finalName} | {batteryPercent}% (Charging={isCharging}, Awake={isAwake}{(pollingHz.HasValue ? $", Polling={pollingHz}Hz" : "")})");

                results.Add(new BatteryReading(
                    Id: $"razer_{attrs.ProductID:X4}",
                    Name: finalName,
                    Vendor: "Razer",
                    Category: category,
                    Protocol: ConnectionProtocol.RazerHyperSpeed,
                    BatteryPercent: isAwake ? batteryPercent.Value : null,
                    IsCharging: isCharging,
                    IsConnected: isAwake,
                    ProviderSource: ProviderName,
                    IsExactPercent: true,
                    PollingRateHz: isAwake ? pollingHz : null
                ));
                } // end using (handle)
            }
        }
        catch (Exception ex)
        {
            diagnostics.Add($"[Razer HID] Error: {ex.Message}");
        }

        return results;
    }

    private static int? QueryRazerPollingRate(SafeFileHandle handle, byte txId, List<string> diagnostics)
    {
        // 1. Try HyperPolling extended GET polling rate (Class 0x00, Cmd 0xC0) with DataSize 0x02 (Viper V3/V4 Pro) and 0x01
        foreach (byte ds in new byte[] { 0x02, 0x01 })
        {
            if (TrySendRazerCommand(handle, txId, cmdClass: 0x00, cmdId: 0xC0, out byte[] resp2, dataSize: ds))
            {
                // For DataSize=2, value is typically in resp[10] (arguments[1]); for DataSize=1, in resp[9] (arguments[0])
                byte code = ds == 0x02 && resp2[10] != 0 ? resp2[10] : resp2[9];
                int? hz = DecodeHyperPollingCode(code);
                if (hz.HasValue)
                {
                    diagnostics.Add($"[Razer HID] Polling 0xC0(ds={ds}) raw=[{resp2[9]:X2},{resp2[10]:X2}] -> {hz}Hz");
                    return hz;
                }
                diagnostics.Add($"[Razer HID] Polling 0xC0(ds={ds}) unknown raw=[{resp2[9]:X2},{resp2[10]:X2}]");
            }
        }

        // 2. Fallback: standard GET polling rate (Class 0x00, Cmd 0x85)
        foreach (byte ds in new byte[] { 0x01, 0x02 })
        {
            if (TrySendRazerCommand(handle, txId, cmdClass: 0x00, cmdId: 0x85, out byte[] resp1, dataSize: ds))
            {
                byte code = ds == 0x02 && resp1[10] != 0 ? resp1[10] : resp1[9];
                int? hz = code switch
                {
                    0x01 => 1000,
                    0x02 => 500,
                    0x04 => 250,
                    0x08 => 125,
                    _ => DecodeHyperPollingCode(code)
                };
                if (hz.HasValue)
                {
                    diagnostics.Add($"[Razer HID] Polling 0x85(ds={ds}) raw=[{resp1[9]:X2},{resp1[10]:X2}] -> {hz}Hz");
                    return hz;
                }
                diagnostics.Add($"[Razer HID] Polling 0x85(ds={ds}) unknown raw=[{resp1[9]:X2},{resp1[10]:X2}]");
            }
        }

        return null;
    }

    private static int? DecodeHyperPollingCode(byte code) => code switch
    {
        0x01 => 8000,
        0x02 => 4000,
        0x04 => 2000,
        0x08 => 1000,
        0x10 => 500,
        0x20 => 250,
        0x40 => 125,
        _ => null
    };

    private static bool TrySendRazerCommand(SafeFileHandle handle, byte txId, byte cmdClass, byte cmdId, out byte[] response, byte dataSize = 0x02)
    {
        response = new byte[91];
        byte[] report = new byte[91];

        report[0] = 0x00; // HID Report ID
        report[1] = 0x00; // Status: New Command
        report[2] = txId; // Transaction ID
        report[3] = 0x00; // Remaining packets (hi)
        report[4] = 0x00; // Remaining packets (lo)
        report[5] = 0x00; // Protocol type
        report[6] = dataSize; // Data size
        report[7] = cmdClass; // Command class
        report[8] = cmdId;    // Command ID
        report[9] = 0x00;
        report[10] = 0x00;

        // Razer CRC = XOR of payload bytes [2..87] (array indices [3..88])
        byte crc = 0;
        for (int i = 3; i <= 88; i++)
            crc ^= report[i];
        report[89] = crc;
        report[90] = 0x00;

        if (!HidD_SetFeature(handle, report, (uint)report.Length))
            return false;

        Thread.Sleep(35);

        response[0] = 0x00;
        if (!HidD_GetFeature(handle, response, (uint)response.Length))
            return false;

        // Status byte 0x02 = Command Successful
        return response[1] == 0x02 && response[7] == cmdClass && response[8] == cmdId;
    }

    private static bool IsNonBatteryRazerDevice(string productName)
    {
        string lower = productName.ToLowerInvariant();
        if (lower.Contains("firefly") || lower.Contains("goliathus") || lower.Contains("strider") ||
            lower.Contains("base station") || lower.Contains("chroma address") || lower.Contains("nommo") ||
            lower.Contains("leviathan") || lower.Contains("seiren") || lower.Contains("kiyo") ||
            lower.Contains("tartarus") || lower.Contains("ornata") || lower.Contains("cynosa") ||
            lower.Contains("huntsman") || lower.Contains("viper 8khz") || lower.Contains("viper mini"))
            return true;

        if (lower.Contains("blackwidow") && !lower.Contains("pro") && !lower.Contains("hyperspeed"))
            return true;

        return false;
    }
}
