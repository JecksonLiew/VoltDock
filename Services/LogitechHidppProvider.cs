using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;
using VoltDock.Models;
using VoltDock.Native;
using static VoltDock.Native.HidNative;
using static VoltDock.Native.SetupApiNative;

namespace VoltDock.Services;

/// <summary>
/// Queries Logitech LIGHTSPEED, Bolt, Unifying, and wired USB devices (VID 0x046D)
/// via native HID++ 2.0 protocol:
/// - 0x1004 Unified Battery (G PRO X 2 LIGHTSPEED, PRO X 2 DEX, Superlight 2, MX Master 3S)
/// - 0x1000 Battery Status (older HID++ 2.0 mice/keyboards/headsets)
/// - 0x1001 Battery Voltage (G PRO Wireless, G703, G903, G502)
/// - 0x1F20 ADC Measurement (G PRO X Wireless, G733, G535, G435 headsets)
/// - 0x0005 Device Name & Type
/// Uses exact HID OutputReportByteLength / InputReportByteLength per interface.
/// </summary>
public class LogitechHidppProvider : IBatteryProvider
{
    public string ProviderName => "Logitech HID++ 2.0";

    private const ushort LOGITECH_VID = 0x046D;
    private const byte REPORT_SHORT = 0x10;
    private const byte REPORT_LONG = 0x11;
    private const byte SW_ID = 0x0A; // Software ID nibble (1..15)

    private static readonly Dictionary<ushort, (string Name, DeviceCategory Category)> KnownLogitechPids = new()
    {
        // Headsets (LIGHTSPEED / Wireless)
        [0x0AF7] = ("Logitech G PRO X 2 LIGHTSPEED", DeviceCategory.Headset),
        [0x0AF6] = ("Logitech G PRO X 2 LIGHTSPEED", DeviceCategory.Headset),
        [0x0B19] = ("Logitech G PRO X 2 LIGHTSPEED", DeviceCategory.Headset),
        [0x0ABA] = ("Logitech G PRO X Wireless", DeviceCategory.Headset),
        [0x0AB5] = ("Logitech G733 LIGHTSPEED", DeviceCategory.Headset),
        [0x0AFE] = ("Logitech G735 Wireless", DeviceCategory.Headset),
        [0x0AC4] = ("Logitech G435 Wireless", DeviceCategory.Headset),
        [0x0AC8] = ("Logitech G535 LIGHTSPEED", DeviceCategory.Headset),
        [0x0AB1] = ("Logitech G935 Wireless", DeviceCategory.Headset),
        [0x0AA8] = ("Logitech Astro A50 X", DeviceCategory.Headset),
        // Mice (direct / wired / dedicated dongles)
        [0xC094] = ("Logitech G PRO X SUPERLIGHT", DeviceCategory.Mouse),
        [0xC09B] = ("Logitech G PRO X SUPERLIGHT 2", DeviceCategory.Mouse),
        [0xC09C] = ("Logitech PRO X SUPERLIGHT 2 DEX", DeviceCategory.Mouse),
        [0xC092] = ("Logitech G203 LIGHTSYNC", DeviceCategory.Mouse),
        [0xC088] = ("Logitech G PRO Wireless", DeviceCategory.Mouse),
        [0xC08D] = ("Logitech G502 LIGHTSPEED", DeviceCategory.Mouse),
        [0xC095] = ("Logitech G502 X LIGHTSPEED", DeviceCategory.Mouse),
        [0xC096] = ("Logitech G502 X PLUS", DeviceCategory.Mouse),
        [0xC090] = ("Logitech G703 LIGHTSPEED", DeviceCategory.Mouse),
        [0xC091] = ("Logitech G903 LIGHTSPEED", DeviceCategory.Mouse),
        // Keyboards & Receivers
        [0xC33E] = ("Logitech G915 LIGHTSPEED", DeviceCategory.Keyboard),
        [0xC343] = ("Logitech G915 TKL LIGHTSPEED", DeviceCategory.Keyboard),
        [0xC547] = ("Logitech LIGHTSPEED Receiver", DeviceCategory.Mouse),
        [0xC539] = ("Logitech LIGHTSPEED Receiver", DeviceCategory.Mouse),
        [0xC53F] = ("Logitech LIGHTSPEED Receiver", DeviceCategory.Mouse),
        [0xC545] = ("Logitech LIGHTSPEED Receiver", DeviceCategory.Mouse),
        [0xC54D] = ("Logitech PRO 2 Receiver", DeviceCategory.Mouse),
        [0xC548] = ("Logitech Logi Bolt Receiver", DeviceCategory.Mouse),
        [0xC52B] = ("Logitech Unifying Receiver", DeviceCategory.Mouse),
    };

    private static readonly HashSet<ushort> MultiSlotReceivers = new()
    {
        0xC52B, 0xC532, 0xC534, 0xC539, 0xC53F, 0xC545, 0xC547, 0xC548, 0xC54D
    };

    public IReadOnlyList<BatteryReading> QueryDevices(List<string> diagnostics)
    {
        var results = new List<BatteryReading>();
        var foundDeviceKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var loggedInterfaces = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        try
        {
            var hidInterfaces = EnumerateDeviceInterfaces(GUID_DEVINTERFACE_HID);
            foreach (var (path, _) in hidInterfaces)
            {
                if (!path.Contains("vid_046d", StringComparison.OrdinalIgnoreCase))
                    continue;

                using var handle = CreateFile(
                    path,
                    GENERIC_READ | GENERIC_WRITE,
                    FILE_SHARE_READ | FILE_SHARE_WRITE,
                    IntPtr.Zero,
                    OPEN_EXISTING,
                    FILE_FLAG_OVERLAPPED,
                    IntPtr.Zero);

                if (handle.IsInvalid)
                {
                    // err=5 (ACCESS_DENIED) is normal for Windows-protected standard mouse/keyboard collections; skip noisy log
                    int err = Marshal.GetLastWin32Error();
                    if (err != 5 && loggedInterfaces.Add($"err_{path}"))
                        diagnostics.Add($"[Logitech HID++] Open failed (err={err}) on {ShortPath(path)}");
                    continue;
                }

                var attrs = new HIDD_ATTRIBUTES { Size = Marshal.SizeOf<HIDD_ATTRIBUTES>() };
                if (!HidD_GetAttributes(handle, ref attrs) || attrs.VendorID != LOGITECH_VID)
                    continue;

                if (!TryGetCaps(handle, out var caps))
                    continue;

                string? usbProductName = ReadProductString(handle);

                // Vendor-defined HID++ usage pages are >= 0xFF00 (0xFF00, 0xFF43, 0xFFA0, etc.)
                if (caps.UsagePage < 0xFF00)
                    continue;

                string ifaceSummary = $"PID=0x{attrs.ProductID:X4} UP=0x{caps.UsagePage:X4} U=0x{caps.Usage:X4} In={caps.InputReportByteLength} Out={caps.OutputReportByteLength} Name='{usbProductName}'";
                if (loggedInterfaces.Add(ifaceSummary))
                    diagnostics.Add($"[Logitech HID++ Scan] {ifaceSummary}");

                bool supportsLong = caps.OutputReportByteLength >= 20 && caps.InputReportByteLength >= 20;
                bool supportsShort = caps.OutputReportByteLength >= 7 && caps.InputReportByteLength >= 7;
                if (!supportsLong && !supportsShort)
                    continue;

                bool isReceiver = MultiSlotReceivers.Contains(attrs.ProductID) ||
                                  (usbProductName?.Contains("Receiver", StringComparison.OrdinalIgnoreCase) ?? false);

                // Modern Logitech Centurion wireless headsets (e.g. G PRO X 2 LIGHTSPEED PID 0x0AF7, G522)
                // use 64-byte Report ID 0x51 frames on UsagePage 0xFFA0 instead of legacy HID++ 0x10/0x11.
                if (caps.UsagePage == 0xFFA0 && caps.OutputReportByteLength == 64 && caps.InputReportByteLength == 64)
                {
                    string centurionKey = $"{attrs.ProductID:X4}_centurion";
                    if (!foundDeviceKeys.Contains(centurionKey))
                    {
                        var headsetReading = QueryCenturionHeadset(handle, attrs.ProductID, usbProductName, diagnostics);
                        if (headsetReading != null)
                        {
                            foundDeviceKeys.Add(centurionKey);
                            results.Add(headsetReading);
                            continue;
                        }
                    }
                }

                // For headsets & direct devices, probe 0xFF (direct) AND 0x01 (wireless slot 1) AND 0x00 (some headsets)
                byte[] deviceIndices = isReceiver
                    ? new byte[] { 0x01, 0x02, 0x03, 0x04, 0x05, 0x06 }
                    : new byte[] { 0xFF, 0x01, 0x00 };

                // Try long report first if supported, then short report if needed
                var reportModes = new List<bool>();
                if (supportsLong) reportModes.Add(true);
                if (supportsShort && caps.OutputReportByteLength == 7) reportModes.Add(false);

                foreach (bool useLong in reportModes)
                {
                    int outLen = caps.OutputReportByteLength;
                    int inLen = caps.InputReportByteLength;

                    foreach (byte devIdx in deviceIndices)
                    {
                        string slotKey = $"{attrs.ProductID:X4}_{devIdx}";
                        if (foundDeviceKeys.Contains(slotKey))
                            continue;

                        var reading = QueryHidppDevice(
                            handle, attrs.ProductID, devIdx, useLong, outLen, inLen, usbProductName, diagnostics);

                        if (reading != null)
                        {
                            foundDeviceKeys.Add(slotKey);
                            results.Add(reading);
                            if (!isReceiver) break; // Found the single device on this headset/mouse dongle
                        }
                    }
                }
            }
        }
        catch (Exception ex)
        {
            diagnostics.Add($"[Logitech HID++] Error: {ex.Message}");
        }

        return results;
    }

    /// <summary>
    /// Queries Logitech Centurion protocol wireless headsets (e.g. G PRO X 2 LIGHTSPEED 046D:0AF7)
    /// via 64-byte Report ID 0x51 frames on UsagePage 0xFFA0.
    /// Request:  51 08 00 03 1a 00 03 00 04 0a ... (64 bytes)
    /// Response: 51 0b ... [8]=0x04 [10]=percent (1-100) [12]=state (0x02=charging, 0x03=full)
    /// </summary>
    private BatteryReading? QueryCenturionHeadset(
        SafeFileHandle handle,
        ushort pid,
        string? usbProductName,
        List<string> diagnostics)
    {
        try
        {
            HidD_FlushQueue(handle);

            byte[] tx = new byte[64];
            tx[0] = 0x51; // Centurion Report ID
            tx[1] = 0x08;
            tx[2] = 0x00;
            tx[3] = 0x03;
            tx[4] = 0x1A;
            tx[5] = 0x00;
            tx[6] = 0x03;
            tx[7] = 0x00;
            tx[8] = 0x04;
            tx[9] = 0x0A;

            if (!WriteOverlapped(handle, tx, timeoutMs: 180))
            {
                diagnostics.Add($"[Logitech Centurion] PID=0x{pid:X4} write failed (err={Marshal.GetLastWin32Error()})");
                return null;
            }

            byte[] rx = new byte[64];
            var deadline = Environment.TickCount64 + 450;

            for (int attempt = 0; attempt < 10; attempt++)
            {
                int remaining = (int)(deadline - Environment.TickCount64);
                if (remaining <= 0) break;

                int read = ReadOverlapped(handle, rx, remaining);
                if (read < 13) break;

                if (rx[0] != 0x51) continue;

                // Log short hex snippet for diagnostics
                string hex = BitConverter.ToString(rx, 0, Math.Min(read, 16));

                // Kind 0x03 is ACK -> keep reading next frame for Kind 0x0B (Battery)
                if (rx[1] == 0x03)
                {
                    diagnostics.Add($"[Logitech Centurion] ACK: {hex}");
                    continue;
                }

                // Kind 0x0B with Battery Tag 0x04 at byte 8
                if (rx[1] == 0x0B && rx[8] == 0x04)
                {
                    int pct = rx[10];
                    byte chargeState = rx[12];
                    if (pct is >= 1 and <= 100)
                    {
                        bool isCharging = chargeState == 0x02;
                        string finalName = !string.IsNullOrWhiteSpace(usbProductName)
                            ? DeviceClassifier.CleanDeviceName(usbProductName)
                            : KnownLogitechPids.TryGetValue(pid, out var known)
                                ? known.Name
                                : $"Logitech Headset ({pid:X4})";

                        if (!finalName.StartsWith("Logitech", StringComparison.OrdinalIgnoreCase))
                            finalName = "Logitech " + finalName;

                        diagnostics.Add($"[Logitech Centurion] PID=0x{pid:X4} -> {finalName} | {pct}% (State=0x{chargeState:X2}, Charging={isCharging}) Raw={hex}");

                        return new BatteryReading(
                            Id: $"logi_centurion_{pid:X4}",
                            Name: finalName,
                            Vendor: "Logitech",
                            Category: DeviceCategory.Headset,
                            Protocol: ConnectionProtocol.Lightspeed24G,
                            BatteryPercent: pct,
                            IsCharging: isCharging,
                            IsConnected: true,
                            ProviderSource: "Logitech Centurion",
                            IsExactPercent: true
                        );
                    }
                }
                else
                {
                    diagnostics.Add($"[Logitech Centurion] Frame: {hex}");
                }
            }
        }
        catch (Exception ex)
        {
            diagnostics.Add($"[Logitech Centurion] PID=0x{pid:X4} error: {ex.Message}");
        }

        return null;
    }

    private BatteryReading? QueryHidppDevice(
        SafeFileHandle handle,
        ushort pid,
        byte devIdx,
        bool useLongReport,
        int outputReportLen,
        int inputReportLen,
        string? usbProductName,
        List<string> diagnostics)
    {
        HidD_FlushQueue(handle);

        // 1. Check HID++ 2.0 responsiveness via Root feature (0x0000) GetProtocolVersion (fn 0x01)
        byte[]? pingResp = SendHidppCommand(
            handle, useLongReport, outputReportLen, inputReportLen,
            devIdx, featureIdx: 0x00, functionId: 0x01, new byte[] { 0x00, 0x00, 0xAA });

        if (pingResp == null) return null;

        // Reject HID++ 1.0 / 2.0 error responses (0x8F / 0xFF)
        if (pingResp[2] == 0x8F || pingResp[2] == 0xFF)
            return null;

        // 2. Discover Battery Feature index:
        //    0x1004 Unified Battery -> 0x1000 Battery Status -> 0x1001 Battery Voltage -> 0x1F20 ADC Measurement (headsets!)
        int? batteryPercent = null;
        bool isCharging = false;
        string batteryFeatureUsed = "";

        byte? unifiedIdx = GetFeatureIndex(handle, useLongReport, outputReportLen, inputReportLen, devIdx, 0x1004);
        if (unifiedIdx.HasValue)
        {
            // Function 0x01: get_status on 0x1004 Unified Battery
            byte[]? status = SendHidppCommand(
                handle, useLongReport, outputReportLen, inputReportLen,
                devIdx, unifiedIdx.Value, 0x01, Array.Empty<byte>());

            if (status != null && status[2] != 0xFF && status[2] != 0x8F)
            {
                int soc = status[4];
                byte levelFlags = status[5];
                byte chargeState = status[6];
                if (soc is >= 1 and <= 100)
                {
                    batteryPercent = soc;
                    isCharging = chargeState is 1 or 2 or 3;
                    batteryFeatureUsed = $"0x1004(chg={chargeState})";
                }
                else if (levelFlags != 0)
                {
                    if ((levelFlags & 0x08) != 0) batteryPercent = 95;
                    else if ((levelFlags & 0x04) != 0) batteryPercent = 65;
                    else if ((levelFlags & 0x02) != 0) batteryPercent = 25;
                    else if ((levelFlags & 0x01) != 0) batteryPercent = 8;
                    isCharging = chargeState is 1 or 2 or 3;
                    batteryFeatureUsed = "0x1004-flags";
                }
            }
        }

        if (!batteryPercent.HasValue)
        {
            byte? battStatusIdx = GetFeatureIndex(handle, useLongReport, outputReportLen, inputReportLen, devIdx, 0x1000);
            if (battStatusIdx.HasValue)
            {
                byte[]? status = SendHidppCommand(
                    handle, useLongReport, outputReportLen, inputReportLen,
                    devIdx, battStatusIdx.Value, 0x00, Array.Empty<byte>());

                if (status != null && status[2] != 0xFF && status[2] != 0x8F)
                {
                    int pct = status[4];
                    if (pct is >= 1 and <= 100)
                    {
                        batteryPercent = pct;
                        isCharging = status[6] is 1 or 2 or 3;
                        batteryFeatureUsed = "0x1000";
                    }
                }
            }
        }

        if (!batteryPercent.HasValue)
        {
            byte? voltageIdx = GetFeatureIndex(handle, useLongReport, outputReportLen, inputReportLen, devIdx, 0x1001);
            if (voltageIdx.HasValue)
            {
                byte[]? status = SendHidppCommand(
                    handle, useLongReport, outputReportLen, inputReportLen,
                    devIdx, voltageIdx.Value, 0x00, Array.Empty<byte>());

                if (status != null && status[2] != 0xFF && status[2] != 0x8F)
                {
                    int mv = (status[4] << 8) | status[5];
                    byte flags = status[6];
                    if (mv is >= 3000 and <= 4500)
                    {
                        batteryPercent = MillivoltsToPercent(mv);
                        isCharging = (flags & 0x80) != 0;
                        batteryFeatureUsed = $"0x1001({mv}mV)";
                    }
                }
            }
        }

        if (!batteryPercent.HasValue)
        {
            // Feature 0x1F20: ADC Measurement (used by Logitech G PRO X / G PRO X 2 / G733 / G535 headsets!)
            byte? adcIdx = GetFeatureIndex(handle, useLongReport, outputReportLen, inputReportLen, devIdx, 0x1F20);
            if (adcIdx.HasValue)
            {
                byte[]? status = SendHidppCommand(
                    handle, useLongReport, outputReportLen, inputReportLen,
                    devIdx, adcIdx.Value, 0x00, Array.Empty<byte>());

                if (status != null && status[2] != 0xFF && status[2] != 0x8F)
                {
                    int mv = (status[4] << 8) | status[5];
                    byte stateByte = status[6];
                    if (mv is >= 3000 and <= 4500)
                    {
                        batteryPercent = HeadsetMillivoltsToPercent(mv);
                        isCharging = stateByte is 0x03 or 0x04 || (stateByte & 0x02) != 0;
                        batteryFeatureUsed = $"0x1F20({mv}mV)";
                    }
                }
            }
        }

        if (!batteryPercent.HasValue)
        {
            diagnostics.Add($"[Logitech HID++] PID=0x{pid:X4} idx=0x{devIdx:X2} responded to ping (ver {pingResp[4]}.{pingResp[5]}), but no battery feature (0x1004/1000/1001/1F20) returned valid level");
            return null;
        }

        // 3. Query Device Name & Type (Feature 0x0005)
        string? hidppName = null;
        DeviceCategory? hidppCategory = null;
        byte? nameFeatureIdx = GetFeatureIndex(handle, useLongReport, outputReportLen, inputReportLen, devIdx, 0x0005);
        if (nameFeatureIdx.HasValue)
        {
            hidppName = ReadDeviceName(handle, useLongReport, outputReportLen, inputReportLen, devIdx, nameFeatureIdx.Value);
            hidppCategory = ReadDeviceType(handle, useLongReport, outputReportLen, inputReportLen, devIdx, nameFeatureIdx.Value);
        }

        string finalName = !string.IsNullOrWhiteSpace(hidppName)
            ? hidppName
            : KnownLogitechPids.TryGetValue(pid, out var known)
                ? known.Name
                : !string.IsNullOrWhiteSpace(usbProductName)
                    ? usbProductName
                    : $"Logitech Device ({pid:X4})";

        finalName = DeviceClassifier.CleanDeviceName(finalName);

        DeviceCategory category = hidppCategory
            ?? (KnownLogitechPids.TryGetValue(pid, out var knownCat) ? knownCat.Category : DeviceClassifier.Classify(finalName, "Logitech"));

        if (category == DeviceCategory.BluetoothOther)
            category = DeviceClassifier.Classify(finalName, "Logitech");

        // 4. Read-only Polling Rate query for mice (0x8061 Extended / 0x8060 Standard) — never modifies settings!
        int? pollingHz = null;
        if (category == DeviceCategory.Mouse)
        {
            pollingHz = QueryLogitechPollingRate(handle, useLongReport, outputReportLen, inputReportLen, devIdx, diagnostics);
        }

        diagnostics.Add($"[Logitech HID++] PID=0x{pid:X4} idx=0x{devIdx:X2} ({batteryFeatureUsed}) -> {finalName} | {batteryPercent}% {(isCharging ? "(Charging)" : "")}{(pollingHz.HasValue ? $" | {pollingHz}Hz" : "")}");

        return new BatteryReading(
            Id: $"logi_{pid:X4}_{devIdx}_{DeviceClassifier.NormalizeKey(finalName)}",
            Name: finalName,
            Vendor: "Logitech",
            Category: category,
            Protocol: ConnectionProtocol.Lightspeed24G,
            BatteryPercent: batteryPercent.Value,
            IsCharging: isCharging,
            IsConnected: true,
            ProviderSource: ProviderName,
            IsExactPercent: true,
            PollingRateHz: pollingHz
        );
    }

    /// <summary>
    /// Read-only query for Logitech mouse polling rate via HID++ 2.0 feature 0x8061 (up to 8000Hz)
    /// or legacy feature 0x8060 (up to 1000Hz). Never writes or alters user settings.
    /// </summary>
    private static int? QueryLogitechPollingRate(
        SafeFileHandle handle, bool useLongReport, int outLen, int inLen, byte devIdx, List<string> diagnostics)
    {
        // 1. Extended Adjustable Report Rate (0x8061) — PRO X 2 DEX, SUPERLIGHT 2, etc.
        //    fn 0x00 = getCapabilities, fn 0x01 = getReportRateList (bitmask), fn 0x02 = getReportRate (current!)
        byte? extIdx = GetFeatureIndex(handle, useLongReport, outLen, inLen, devIdx, 0x8061);
        if (extIdx.HasValue)
        {
            byte[]? resp2 = SendHidppCommand(handle, useLongReport, outLen, inLen, devIdx, extIdx.Value, 0x02, Array.Empty<byte>());
            if (resp2 != null && resp2[2] != 0xFF && resp2[2] != 0x8F)
            {
                diagnostics.Add($"[Logitech HID++] 0x8061 fn2 raw={BitConverter.ToString(resp2, 4, 4)}");
                byte code = resp2[4];
                int? hz = code switch
                {
                    0 => 125,
                    1 => 250,
                    2 => 500,
                    3 => 1000,
                    4 => 2000,
                    5 => 4000,
                    6 => 8000,
                    _ => null
                };
                if (hz.HasValue) return hz;
            }
        }

        // 2. Standard Adjustable Report Rate (0x8060) — G PRO Wireless, SUPERLIGHT 1, G502, etc.
        byte? stdIdx = GetFeatureIndex(handle, useLongReport, outLen, inLen, devIdx, 0x8060);
        if (stdIdx.HasValue)
        {
            // Function 0x01: getReportRate -> resp[4] = interval in ms (1=1000Hz, 2=500Hz, 4=250Hz, 8=125Hz)
            byte[]? resp = SendHidppCommand(handle, useLongReport, outLen, inLen, devIdx, stdIdx.Value, 0x01, Array.Empty<byte>());
            if (resp != null && resp[2] != 0xFF && resp[2] != 0x8F)
            {
                int ms = resp[4];
                if (ms is 1 or 2 or 4 or 8)
                    return 1000 / ms;
            }
        }

        return null;
    }

    private static byte? GetFeatureIndex(SafeFileHandle handle, bool useLongReport, int outLen, int inLen, byte devIdx, ushort featureId)
    {
        byte[]? resp = SendHidppCommand(
            handle, useLongReport, outLen, inLen, devIdx,
            featureIdx: 0x00, functionId: 0x00,
            new[] { (byte)(featureId >> 8), (byte)(featureId & 0xFF), (byte)0x00 });

        if (resp == null || resp[2] == 0xFF || resp[2] == 0x8F)
            return null;

        byte idx = resp[4];
        return idx == 0 ? null : idx;
    }

    private static string? ReadDeviceName(SafeFileHandle handle, bool useLongReport, int outLen, int inLen, byte devIdx, byte nameFeatureIdx)
    {
        byte[]? countResp = SendHidppCommand(handle, useLongReport, outLen, inLen, devIdx, nameFeatureIdx, 0x00, Array.Empty<byte>());
        if (countResp == null || countResp[2] == 0xFF || countResp[2] == 0x8F) return null;

        int totalLen = countResp[4];
        if (totalLen <= 0 || totalLen > 64) return null;

        int chunkCap = useLongReport ? 16 : 3;
        var sb = new StringBuilder(totalLen);
        int offset = 0;

        while (offset < totalLen)
        {
            byte[]? chunk = SendHidppCommand(handle, useLongReport, outLen, inLen, devIdx, nameFeatureIdx, 0x01, new[] { (byte)offset });
            if (chunk == null || chunk[2] == 0xFF || chunk[2] == 0x8F) break;

            int toCopy = Math.Min(chunkCap, totalLen - offset);
            for (int i = 0; i < toCopy && (4 + i) < chunk.Length; i++)
            {
                byte b = chunk[4 + i];
                if (b == 0) break;
                sb.Append((char)b);
            }
            offset += chunkCap;
        }

        string result = sb.ToString().Trim();
        return string.IsNullOrWhiteSpace(result) ? null : result;
    }

    private static DeviceCategory? ReadDeviceType(SafeFileHandle handle, bool useLongReport, int outLen, int inLen, byte devIdx, byte nameFeatureIdx)
    {
        byte[]? resp = SendHidppCommand(handle, useLongReport, outLen, inLen, devIdx, nameFeatureIdx, 0x02, Array.Empty<byte>());
        if (resp == null || resp[2] == 0xFF || resp[2] == 0x8F) return null;

        return resp[4] switch
        {
            0 => DeviceCategory.Keyboard,
            3 or 4 or 5 => DeviceCategory.Mouse,
            8 => DeviceCategory.Headset,
            _ => null
        };
    }

    private static byte[]? SendHidppCommand(
        SafeFileHandle handle,
        bool useLongReport,
        int outputReportLen,
        int inputReportLen,
        byte devIdx,
        byte featureIdx,
        byte functionId,
        byte[] parameters)
    {
        // IMPORTANT: On Windows HID WriteFile, buffer size MUST match caps.OutputReportByteLength!
        int txLen = Math.Max(outputReportLen, useLongReport ? 20 : 7);
        int rxLen = Math.Max(inputReportLen, 20);

        byte[] tx = new byte[txLen];
        tx[0] = useLongReport ? REPORT_LONG : REPORT_SHORT;
        tx[1] = devIdx;
        tx[2] = featureIdx;
        tx[3] = (byte)((functionId << 4) | (SW_ID & 0x0F));

        for (int i = 0; i < parameters.Length && (4 + i) < txLen; i++)
            tx[4 + i] = parameters[i];

        if (!WriteOverlapped(handle, tx, timeoutMs: 140))
            return null;

        byte[] rx = new byte[rxLen];
        var deadline = Environment.TickCount64 + 190;
        for (int attempt = 0; attempt < 8; attempt++)
        {
            int remaining = (int)(deadline - Environment.TickCount64);
            if (remaining <= 0) break;

            int bytesRead = ReadOverlapped(handle, rx, remaining);
            if (bytesRead < 7) break;

            if (rx[0] != REPORT_SHORT && rx[0] != REPORT_LONG)
                continue;

            // Some headsets reply with 0xFF even when queried with 0x01 or vice versa
            if (rx[1] != devIdx && devIdx != 0xFF)
                continue;

            bool isError = rx[2] == 0x8F || rx[2] == 0xFF;
            bool matchesCmd = rx[2] == featureIdx && (rx[3] & 0x0F) == SW_ID;

            if (isError || matchesCmd)
                return rx;
        }

        return null;
    }

    private static int MillivoltsToPercent(int mv)
    {
        if (mv >= 4180) return 100;
        if (mv >= 4060) return 90 + (mv - 4060) * 10 / 120;
        if (mv >= 3950) return 75 + (mv - 3950) * 15 / 110;
        if (mv >= 3830) return 50 + (mv - 3830) * 25 / 120;
        if (mv >= 3730) return 25 + (mv - 3730) * 25 / 100;
        if (mv >= 3600) return 10 + (mv - 3600) * 15 / 130;
        if (mv >= 3450) return Math.Max(1, (mv - 3450) * 10 / 150);
        return 1;
    }

    private static int HeadsetMillivoltsToPercent(int mv)
    {
        // Logitech G wireless headset Li-Po discharge curve (G PRO X / G733 / G535 / G PRO X 2)
        if (mv >= 4080) return 100;
        if (mv >= 3980) return 85 + (mv - 3980) * 15 / 100;
        if (mv >= 3880) return 65 + (mv - 3880) * 20 / 100;
        if (mv >= 3780) return 40 + (mv - 3780) * 25 / 100;
        if (mv >= 3680) return 20 + (mv - 3680) * 20 / 100;
        if (mv >= 3550) return 5 + (mv - 3550) * 15 / 130;
        return 1;
    }

    private static string ShortPath(string path)
        => path.Length > 48 ? path[..48] + "..." : path;
}
