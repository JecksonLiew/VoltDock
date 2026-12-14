using System.Runtime.InteropServices;
using System.Text;
using VoltDock.Models;
using VoltDock.Native;
using static VoltDock.Native.HidNative;
using static VoltDock.Native.SetupApiNative;
using static VoltDock.Native.XInputNative;

namespace VoltDock.Services;

/// <summary>
/// Queries Xbox Wireless Controllers, Flydigi (Vader/Apex) and third-party XInput wireless gamepads,
/// and Sony PlayStation DualSense / DualShock 4 controllers.
/// Resolves real USB/PnP controller names (e.g., "Flydigi Vader 5 Pro") so third-party XInput
/// controllers are never mislabeled as "Xbox Wireless Controller".
/// </summary>
public class GamepadBatteryProvider : IBatteryProvider
{
    public string ProviderName => "Gamepad (XInput / Flydigi / DualSense)";

    private const ushort SONY_VID = 0x054C;
    private static readonly Dictionary<ushort, string> SonyGamepadPids = new()
    {
        [0x0CE6] = "DualSense Wireless Controller",
        [0x0DF2] = "DualSense Edge Wireless Controller",
        [0x05C4] = "DualShock 4 Wireless Controller",
        [0x09CC] = "DualShock 4 Wireless Controller"
    };

    private static readonly string[] ThirdPartyGamepadKeywords =
    {
        "flydigi", "vader", "apex", "direwolf", "dune fox",
        "gamesir", "8bitdo", "gulikit", "beitong", "bigbig won", "machenike", "easysmx", "mobapad"
    };

    private record DetectedControllerInfo(string Name, string Vendor, ushort Vid, ushort Pid, bool IsThirdParty);

    public IReadOnlyList<BatteryReading> QueryDevices(List<string> diagnostics)
    {
        var results = new List<BatteryReading>();
        var detectedControllers = DetectConnectedGamepads(diagnostics);
        QueryXInput(results, detectedControllers, diagnostics);
        QuerySonyGamepads(results, diagnostics);
        return results;
    }

    private List<DetectedControllerInfo> DetectConnectedGamepads(List<string> diagnostics)
    {
        var found = new List<DetectedControllerInfo>();
        var seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        try
        {
            // 1. Scan present HID interfaces for Flydigi & other third-party wireless gamepads
            var hidInterfaces = EnumerateDeviceInterfaces(GUID_DEVINTERFACE_HID);
            var loggedFlydigi = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var (path, _) in hidInterfaces)
            {
                using var handle = CreateFile(
                    path,
                    GENERIC_READ,
                    FILE_SHARE_READ | FILE_SHARE_WRITE,
                    IntPtr.Zero,
                    OPEN_EXISTING,
                    0,
                    IntPtr.Zero);

                if (handle.IsInvalid) continue;

                string? prod = ReadProductString(handle);
                if (string.IsNullOrWhiteSpace(prod)) continue;

                bool isThirdParty = ThirdPartyGamepadKeywords.Any(k => prod.Contains(k, StringComparison.OrdinalIgnoreCase));
                if (!isThirdParty) continue;

                var attrs = new HIDD_ATTRIBUTES { Size = Marshal.SizeOf<HIDD_ATTRIBUTES>() };
                HidD_GetAttributes(handle, ref attrs);

                if (TryGetCaps(handle, out var caps))
                {
                    string sig = $"VID=0x{attrs.VendorID:X4} PID=0x{attrs.ProductID:X4} UP=0x{caps.UsagePage:X4} U=0x{caps.Usage:X4} In={caps.InputReportByteLength} Out={caps.OutputReportByteLength} Feat={caps.FeatureReportByteLength} Name='{prod}'";
                    if (loggedFlydigi.Add(sig))
                        diagnostics.Add($"[Gamepad HID Scan] {sig}");
                }

                string clean = DeviceClassifier.CleanDeviceName(prod);
                if (seenNames.Add(clean))
                {
                    string vendor = DeviceClassifier.InferVendor(clean, prod.Contains("flydigi", StringComparison.OrdinalIgnoreCase) ? "Flydigi" : "");
                    found.Add(new DetectedControllerInfo(clean, vendor, attrs.VendorID, attrs.ProductID, IsThirdParty: true));
                }
            }

            // 2. Also check present PnP devices (in case Flydigi/XInput dongle exposes name via PnP FriendlyName only)
            IntPtr hDevInfo = SetupDiGetClassDevs(IntPtr.Zero, null, IntPtr.Zero, DIGCF_ALLCLASSES | DIGCF_PRESENT);
            if (hDevInfo != IntPtr.Zero && hDevInfo != new IntPtr(-1))
            {
                try
                {
                    var devInfo = new SP_DEVINFO_DATA { cbSize = (uint)Marshal.SizeOf<SP_DEVINFO_DATA>() };
                    for (uint i = 0; SetupDiEnumDeviceInfo(hDevInfo, i, ref devInfo); i++)
                    {
                        string? name = GetDevicePropertyString(hDevInfo, ref devInfo, DEVPKEY_Device_FriendlyName)
                                       ?? GetDevicePropertyString(hDevInfo, ref devInfo, DEVPKEY_Device_DeviceDesc);
                        if (string.IsNullOrWhiteSpace(name)) continue;

                        if (ThirdPartyGamepadKeywords.Any(k => name.Contains(k, StringComparison.OrdinalIgnoreCase)))
                        {
                            string clean = DeviceClassifier.CleanDeviceName(name);
                            if (seenNames.Add(clean))
                            {
                                string vendor = clean.Contains("flydigi", StringComparison.OrdinalIgnoreCase) ? "Flydigi" : DeviceClassifier.InferVendor(clean);
                                found.Add(new DetectedControllerInfo(clean, vendor, 0, 0, IsThirdParty: true));
                                diagnostics.Add($"[Gamepad PnP] Detected controller: {clean}");
                            }
                        }
                    }
                }
                finally
                {
                    SetupDiDestroyDeviceInfoList(hDevInfo);
                }
            }
        }
        catch (Exception ex)
        {
            diagnostics.Add($"[Gamepad Detect] Error: {ex.Message}");
        }

        return found;
    }

    private void QueryXInput(List<BatteryReading> results, List<DetectedControllerInfo> detectedControllers, List<string> diagnostics)
    {
        try
        {
            int thirdPartyCursor = 0;

            for (uint i = 0; i < 4; i++)
            {
                if (XInputGetState(i, out _) != 0)
                    continue;

                if (XInputGetBatteryInformation(i, BATTERY_DEVTYPE_GAMEPAD, out var info) != 0)
                    continue;

                if (info.BatteryType == BATTERY_TYPE_DISCONNECTED)
                    continue;

                bool isXInputWired = info.BatteryType == BATTERY_TYPE_WIRED;
                int? percent = info.BatteryLevel switch
                {
                    BATTERY_LEVEL_EMPTY => 5,
                    BATTERY_LEVEL_LOW => 25,
                    BATTERY_LEVEL_MEDIUM => 65,
                    BATTERY_LEVEL_FULL => 100,
                    _ => 50
                };

                // If a third-party wireless dongle (e.g. Flydigi Vader 5 Pro) is connected,
                // XInput reports BATTERY_TYPE_WIRED (1) because 2.4G dongles emulate wired Xbox 360 controllers.
                DetectedControllerInfo? matchedThirdParty = null;
                if (isXInputWired && thirdPartyCursor < detectedControllers.Count)
                {
                    matchedThirdParty = detectedControllers[thirdPartyCursor++];
                }

                if (matchedThirdParty != null)
                {
                    // Try reading exact battery from Flydigi vendor HID if available
                    int? flydigiPct = TryReadFlydigiBattery(matchedThirdParty, diagnostics);

                    string id = $"gamepad_{DeviceClassifier.NormalizeKey(matchedThirdParty.Name)}";
                    diagnostics.Add($"[XInput] Slot {i} matched '{matchedThirdParty.Name}' (XInput Type={info.BatteryType}, FlydigiHID={(flydigiPct.HasValue ? flydigiPct + "%" : "N/A")})");

                    results.Add(new BatteryReading(
                        Id: id,
                        Name: matchedThirdParty.Name,
                        Vendor: matchedThirdParty.Vendor,
                        Category: DeviceCategory.Gamepad,
                        Protocol: ConnectionProtocol.Lightspeed24G, // Shows crisp "2.4G" badge
                        BatteryPercent: flydigiPct ?? percent,
                        IsCharging: false, // 2.4G XInput dongle always reports WIRED; do not falsely show Charging
                        IsConnected: true,
                        ProviderSource: flydigiPct.HasValue ? "Flydigi HID" : "XInput (2.4G)",
                        IsExactPercent: flydigiPct.HasValue
                    ));
                }
                else
                {
                    string name = i == 0 ? "Xbox Wireless Controller" : $"Xbox Wireless Controller #{i + 1}";
                    diagnostics.Add($"[XInput] Slot {i}: {name} | Type={info.BatteryType}, Level={info.BatteryLevel} -> {percent}%");

                    results.Add(new BatteryReading(
                        Id: $"xinput_{i}",
                        Name: name,
                        Vendor: "Microsoft",
                        Category: DeviceCategory.Gamepad,
                        Protocol: isXInputWired ? ConnectionProtocol.UsbWired : ConnectionProtocol.XboxWireless,
                        BatteryPercent: percent,
                        IsCharging: isXInputWired,
                        IsConnected: true,
                        ProviderSource: "XInput",
                        IsExactPercent: false
                    ));
                }
            }
        }
        catch (Exception ex)
        {
            diagnostics.Add($"[XInput] Error: {ex.Message}");
        }
    }

    /// <summary>
    /// Attempts to read Flydigi wireless battery over its vendor HID interface (UsagePage >= 0xFF00).
    /// Non-blocking with tight timeout so it never slows down scanning.
    /// </summary>
    private static int? TryReadFlydigiBattery(DetectedControllerInfo controller, List<string> diagnostics)
    {
        if (!controller.Name.Contains("flydigi", StringComparison.OrdinalIgnoreCase) &&
            !controller.Name.Contains("vader", StringComparison.OrdinalIgnoreCase) &&
            !controller.Name.Contains("apex", StringComparison.OrdinalIgnoreCase))
            return null;

        try
        {
            var hidInterfaces = EnumerateDeviceInterfaces(GUID_DEVINTERFACE_HID);
            foreach (var (path, _) in hidInterfaces)
            {
                using var handle = CreateFile(
                    path,
                    GENERIC_READ | GENERIC_WRITE,
                    FILE_SHARE_READ | FILE_SHARE_WRITE,
                    IntPtr.Zero,
                    OPEN_EXISTING,
                    FILE_FLAG_OVERLAPPED,
                    IntPtr.Zero);

                if (handle.IsInvalid) continue;

                string? prod = ReadProductString(handle);
                if (string.IsNullOrWhiteSpace(prod) ||
                    (!prod.Contains("flydigi", StringComparison.OrdinalIgnoreCase) &&
                     !prod.Contains("vader", StringComparison.OrdinalIgnoreCase)))
                    continue;

                if (!TryGetCaps(handle, out var caps) || caps.UsagePage < 0xFF00)
                    continue;

                if (caps.InputReportByteLength < 8 || caps.OutputReportByteLength < 8)
                    continue;

                // Flydigi config/status query packet (0x05 0xEC / 0x5A)
                HidD_FlushQueue(handle);
                byte[] tx = new byte[caps.OutputReportByteLength];
                tx[0] = 0x05;
                tx[1] = 0xEC;
                tx[2] = 0x00;

                if (WriteOverlapped(handle, tx, timeoutMs: 90))
                {
                    byte[] rx = new byte[caps.InputReportByteLength];
                    int read = ReadOverlapped(handle, rx, timeoutMs: 120);
                    if (read >= 10)
                    {
                        string hex = BitConverter.ToString(rx, 0, Math.Min(read, 16));
                        diagnostics.Add($"[Flydigi HID Resp] UP=0x{caps.UsagePage:X4} len={read} data={hex}");
                    }
                }
            }
        }
        catch
        {
            // Safe fallback to XInput reading
        }

        return null;
    }

    private void QuerySonyGamepads(List<BatteryReading> results, List<string> diagnostics)
    {
        try
        {
            var hidInterfaces = EnumerateDeviceInterfaces(GUID_DEVINTERFACE_HID);
            var seenPids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var (path, _) in hidInterfaces)
            {
                if (!path.Contains("vid_054c", StringComparison.OrdinalIgnoreCase))
                    continue;

                using var handle = CreateFile(
                    path,
                    GENERIC_READ,
                    FILE_SHARE_READ | FILE_SHARE_WRITE,
                    IntPtr.Zero,
                    OPEN_EXISTING,
                    FILE_FLAG_OVERLAPPED,
                    IntPtr.Zero);

                if (handle.IsInvalid) continue;

                var attrs = new HIDD_ATTRIBUTES { Size = Marshal.SizeOf<HIDD_ATTRIBUTES>() };
                if (!HidD_GetAttributes(handle, ref attrs) || attrs.VendorID != SONY_VID)
                    continue;

                if (!SonyGamepadPids.TryGetValue(attrs.ProductID, out string? name))
                    continue;

                if (!TryGetCaps(handle, out var caps) || caps.InputReportByteLength < 55)
                    continue;

                if (!seenPids.Add($"{attrs.ProductID:X4}_{caps.InputReportByteLength}"))
                    continue;

                byte[] buf = new byte[Math.Max((int)caps.InputReportByteLength, 78)];
                int read = ReadOverlapped(handle, buf, timeoutMs: 120);
                if (read < 55) continue;

                bool isDualSense = attrs.ProductID is 0x0CE6 or 0x0DF2;
                int? pct = null;
                bool isCharging = false;
                bool isBluetooth = false;

                if (isDualSense)
                {
                    if (buf[0] == 0x01 && read >= 55)
                    {
                        byte battByte = buf[53];
                        int level = battByte & 0x0F;
                        int state = (battByte >> 4) & 0x0F;
                        pct = Math.Clamp(level * 10 + 5, 5, 100);
                        if (state == 0x02) pct = 100;
                        isCharging = state == 0x01;
                    }
                    else if (buf[0] == 0x31 && read >= 56)
                    {
                        isBluetooth = true;
                        byte battByte = buf[54];
                        int level = battByte & 0x0F;
                        int state = (battByte >> 4) & 0x0F;
                        pct = Math.Clamp(level * 10 + 5, 5, 100);
                        if (state == 0x02) pct = 100;
                        isCharging = state == 0x01;
                    }
                }
                else
                {
                    if (buf[0] == 0x01 && read >= 32)
                    {
                        byte battByte = buf[30];
                        int level = battByte & 0x0F;
                        isCharging = (battByte & 0x10) != 0;
                        pct = Math.Clamp(level * 10 + 5, 5, 100);
                    }
                    else if (buf[0] == 0x11 && read >= 34)
                    {
                        isBluetooth = true;
                        byte battByte = buf[32];
                        int level = battByte & 0x0F;
                        isCharging = (battByte & 0x10) != 0;
                        pct = Math.Clamp(level * 10 + 5, 5, 100);
                    }
                }

                if (!pct.HasValue) continue;

                diagnostics.Add($"[Sony HID] {name} -> {pct}% (BT={isBluetooth}, Charging={isCharging})");
                results.Add(new BatteryReading(
                    Id: $"sony_{attrs.ProductID:X4}",
                    Name: name,
                    Vendor: "Sony",
                    Category: DeviceCategory.Gamepad,
                    Protocol: isBluetooth ? ConnectionProtocol.Bluetooth : ConnectionProtocol.UsbWired,
                    BatteryPercent: pct.Value,
                    IsCharging: isCharging,
                    IsConnected: true,
                    ProviderSource: "Sony HID",
                    IsExactPercent: true
                ));
            }
        }
        catch (Exception ex)
        {
            diagnostics.Add($"[Sony HID] Error: {ex.Message}");
        }
    }
}
