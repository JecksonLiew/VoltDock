using System.Runtime.InteropServices;
using System.Text;
using VoltDock.Models;
using VoltDock.Native;
using static VoltDock.Native.SetupApiNative;

namespace VoltDock.Services;

/// <summary>
/// Queries Windows PnP device nodes for Bluetooth Classic (HFP/Hands-Free), Bluetooth LE,
/// and Windows 11 native wireless battery properties (DEVPKEY_Bluetooth_BatteryLevel,
/// DEVPKEY_Device_BatteryPlusCharging). Groups multi-node devices cleanly by ContainerId.
/// </summary>
public class WindowsBluetoothProvider : IBatteryProvider
{
    public string ProviderName => "Windows PnP / Bluetooth";

    private static readonly Guid LocalComputerContainerId = new("00000000-0000-0000-ffff-ffffffffffff");

    private sealed class ContainerAggregate
    {
        public Guid ContainerId { get; init; }
        public string BestName { get; set; } = string.Empty;
        public int NamePriority { get; set; } = -1;
        public string Vendor { get; set; } = string.Empty;
        public int? BatteryPercent { get; set; }
        public bool IsCharging { get; set; }
        public bool? ExplicitAepConnected { get; set; }
        public bool FallbackNodeStarted { get; set; }
        public bool IsConnected => ExplicitAepConnected ?? FallbackNodeStarted;
        public bool IsBluetooth { get; set; }
        public bool IsBle { get; set; }
        public uint? ClassOfDevice { get; set; }
        public string? BluetoothAddress { get; set; }
    }

    public IReadOnlyList<BatteryReading> QueryDevices(List<string> diagnostics)
    {
        var containers = new Dictionary<Guid, ContainerAggregate>();

        try
        {
            // Pass 1: Present devices across all classes (captures BT, BLE, Audio HFP, HID battery nodes)
            ScanDeviceSet(IntPtr.Zero, DIGCF_ALLCLASSES | DIGCF_PRESENT, isPresentPass: true, containers);

            // Pass 2: All Bluetooth class devices including currently disconnected paired devices
            Guid btClass = GUID_DEVCLASS_BLUETOOTH;
            IntPtr hBtAll = SetupDiGetClassDevs(ref btClass, null, IntPtr.Zero, 0);
            if (hBtAll != IntPtr.Zero && hBtAll != new IntPtr(-1))
            {
                try
                {
                    EnumerateIntoContainers(hBtAll, isPresentPass: false, containers);
                }
                finally
                {
                    SetupDiDestroyDeviceInfoList(hBtAll);
                }
            }
        }
        catch (Exception ex)
        {
            diagnostics.Add($"[PnP] Scan error: {ex.Message}");
        }

        var results = new List<BatteryReading>();
        foreach (var agg in containers.Values)
        {
            // Keep devices that either reported a battery OR are paired Bluetooth peripherals
            bool hasBattery = agg.BatteryPercent.HasValue;
            bool isPairedPeripheral = agg.IsBluetooth && !string.IsNullOrWhiteSpace(agg.BestName) &&
                                      !DeviceClassifier.IsGenericSubNodeName(agg.BestName);

            if (!hasBattery && !isPairedPeripheral) continue;
            if (string.IsNullOrWhiteSpace(agg.BestName)) continue;

            string cleanName = DeviceClassifier.CleanDeviceName(agg.BestName);
            string vendor = DeviceClassifier.InferVendor(cleanName, agg.Vendor);
            DeviceCategory category = DeviceClassifier.Classify(cleanName, vendor, agg.ClassOfDevice);

            // Filter out host adapters / phones / unrelated system nodes if they have no battery
            if (!hasBattery && IsLikelyNonPeripheral(cleanName, agg.ClassOfDevice))
                continue;

            ConnectionProtocol protocol = agg.IsBle
                ? ConnectionProtocol.BluetoothLE
                : agg.IsBluetooth
                    ? ConnectionProtocol.Bluetooth
                    : ConnectionProtocol.Unknown;

            string id = !string.IsNullOrEmpty(agg.BluetoothAddress)
                ? $"bt_{agg.BluetoothAddress}"
                : $"pnp_{agg.ContainerId:N}";

            results.Add(new BatteryReading(
                Id: id,
                Name: cleanName,
                Vendor: vendor,
                Category: category,
                Protocol: protocol,
                BatteryPercent: agg.IsConnected ? agg.BatteryPercent : null,
                IsCharging: agg.IsConnected && agg.IsCharging,
                IsConnected: agg.IsConnected,
                ProviderSource: ProviderName,
                IsExactPercent: true,
                ContainerKey: agg.ContainerId.ToString("N")
            ));

            diagnostics.Add($"[PnP] {cleanName} | Conn={agg.IsConnected} | Batt={agg.BatteryPercent?.ToString() ?? "-"}% | Proto={protocol}");
        }

        return results;
    }

    private static void ScanDeviceSet(IntPtr classGuid, uint flags, bool isPresentPass, Dictionary<Guid, ContainerAggregate> containers)
    {
        IntPtr hDevInfo = SetupDiGetClassDevs(classGuid, null, IntPtr.Zero, flags);
        if (hDevInfo == IntPtr.Zero || hDevInfo == new IntPtr(-1))
            return;

        try
        {
            EnumerateIntoContainers(hDevInfo, isPresentPass, containers);
        }
        finally
        {
            SetupDiDestroyDeviceInfoList(hDevInfo);
        }
    }

    private static void EnumerateIntoContainers(IntPtr hDevInfo, bool isPresentPass, Dictionary<Guid, ContainerAggregate> containers)
    {
        var devInfo = new SP_DEVINFO_DATA { cbSize = (uint)Marshal.SizeOf<SP_DEVINFO_DATA>() };
        var instIdBuf = new StringBuilder(512);

        for (uint i = 0; SetupDiEnumDeviceInfo(hDevInfo, i, ref devInfo); i++)
        {
            Guid? containerId = GetDevicePropertyGuid(hDevInfo, ref devInfo, DEVPKEY_Device_ContainerId);
            if (!containerId.HasValue || containerId.Value == Guid.Empty || containerId.Value == LocalComputerContainerId)
                continue;

            instIdBuf.Clear();
            string instanceId = SetupDiGetDeviceInstanceIdW(hDevInfo, ref devInfo, instIdBuf, (uint)instIdBuf.Capacity, out _)
                ? instIdBuf.ToString()
                : string.Empty;

            bool isBtNode = instanceId.StartsWith("BTH\\", StringComparison.OrdinalIgnoreCase) ||
                            instanceId.StartsWith("BTHENUM\\", StringComparison.OrdinalIgnoreCase) ||
                            instanceId.StartsWith("BTHLE\\", StringComparison.OrdinalIgnoreCase) ||
                            instanceId.StartsWith("BTHLEDEVICE\\", StringComparison.OrdinalIgnoreCase) ||
                            instanceId.StartsWith("BTHHFENUM\\", StringComparison.OrdinalIgnoreCase);

            bool isBleNode = instanceId.StartsWith("BTHLE\\", StringComparison.OrdinalIgnoreCase) ||
                             instanceId.StartsWith("BTHLEDEVICE\\", StringComparison.OrdinalIgnoreCase);

            // Read battery properties
            byte? btBattery = GetDevicePropertyByte(hDevInfo, ref devInfo, DEVPKEY_Bluetooth_BatteryLevel);
            byte? win11Battery = GetDevicePropertyByte(hDevInfo, ref devInfo, DEVPKEY_Device_BatteryPlusCharging)
                                 ?? GetDevicePropertyByte(hDevInfo, ref devInfo, DEVPKEY_Bluetooth_BatteryAlt);

            int? battery = null;
            if (btBattery.HasValue && btBattery.Value <= 100) battery = btBattery.Value;
            else if (win11Battery.HasValue && win11Battery.Value <= 100) battery = win11Battery.Value;

            // Skip non-Bluetooth nodes unless they expose a battery property or belong to an already-seen BT container
            if (!isBtNode && !battery.HasValue && !containers.ContainsKey(containerId.Value))
                continue;

            if (!containers.TryGetValue(containerId.Value, out var agg))
            {
                agg = new ContainerAggregate { ContainerId = containerId.Value };
                containers[containerId.Value] = agg;
            }

            if (isBtNode) agg.IsBluetooth = true;
            if (isBleNode) agg.IsBle = true;

            // Check connection status: explicit DEVPKEY_Aep_IsConnected is authoritative!
            bool? aepConnected = GetDevicePropertyBool(hDevInfo, ref devInfo, DEVPKEY_Aep_IsConnected);
            if (aepConnected.HasValue)
            {
                if (aepConnected.Value)
                    agg.ExplicitAepConnected = true;
                else if (agg.ExplicitAepConnected != true)
                    agg.ExplicitAepConnected = false;
            }

            if (isPresentPass && battery.HasValue && !agg.ExplicitAepConnected.HasValue)
            {
                if (CM_Get_DevNode_Status(out uint status, out uint problem, devInfo.DevInst, 0) == 0 &&
                    (status & DN_STARTED) != 0 && problem == 0)
                {
                    agg.FallbackNodeStarted = true;
                }
            }

            if (battery.HasValue)
            {
                agg.BatteryPercent = battery.Value;
                string? chargingText = GetDevicePropertyString(hDevInfo, ref devInfo, DEVPKEY_Device_BatteryPlusChargingText);
                if (!string.IsNullOrEmpty(chargingText) &&
                    (chargingText.Contains("charging", StringComparison.OrdinalIgnoreCase) || chargingText.Contains("充电")))
                {
                    agg.IsCharging = true;
                }
            }

            // Class of device & BT address
            if (!agg.ClassOfDevice.HasValue)
                agg.ClassOfDevice = GetDevicePropertyUInt32(hDevInfo, ref devInfo, DEVPKEY_Bluetooth_ClassOfDevice);

            if (string.IsNullOrEmpty(agg.BluetoothAddress))
                agg.BluetoothAddress = GetDevicePropertyString(hDevInfo, ref devInfo, DEVPKEY_Bluetooth_DeviceAddress);

            // Pick best human-friendly name
            string? friendly = GetDevicePropertyString(hDevInfo, ref devInfo, DEVPKEY_Device_FriendlyName);
            string? desc = GetDevicePropertyString(hDevInfo, ref devInfo, DEVPKEY_Device_DeviceDesc);
            string? mfg = GetDevicePropertyString(hDevInfo, ref devInfo, DEVPKEY_Device_Manufacturer);

            if (!string.IsNullOrWhiteSpace(mfg) && string.IsNullOrWhiteSpace(agg.Vendor))
                agg.Vendor = mfg;

            ConsiderName(agg, friendly, isRootBt: instanceId.StartsWith("BTHENUM\\DEV_", StringComparison.OrdinalIgnoreCase) ||
                                                  instanceId.StartsWith("BTHLE\\DEV_", StringComparison.OrdinalIgnoreCase));
            ConsiderName(agg, desc, isRootBt: false);
        }
    }

    private static void ConsiderName(ContainerAggregate agg, string? candidate, bool isRootBt)
    {
        if (string.IsNullOrWhiteSpace(candidate)) return;
        if (DeviceClassifier.IsGenericSubNodeName(candidate)) return;

        int priority = isRootBt ? 10 : 5;
        if (candidate.Contains("Hands-Free", StringComparison.OrdinalIgnoreCase) ||
            candidate.Contains("Avrcp", StringComparison.OrdinalIgnoreCase))
            priority = 2;

        if (priority > agg.NamePriority || (priority == agg.NamePriority && candidate.Length < agg.BestName.Length))
        {
            agg.BestName = candidate;
            agg.NamePriority = priority;
        }
    }

    private static bool IsLikelyNonPeripheral(string name, uint? cod)
    {
        string lower = name.ToLowerInvariant();
        if (lower.Contains("iphone") || lower.Contains("galaxy") || lower.Contains("pixel") ||
            lower.Contains("huawei") || lower.Contains("xiaomi") || lower.Contains("ipad") ||
            lower.Contains("macbook") || lower.Contains("desktop-") || lower.Contains("laptop-") ||
            lower.Contains("tv"))
            return true;

        if (cod.HasValue && cod.Value != 0)
        {
            uint major = (cod.Value >> 8) & 0x1F;
            // Major 0x01 = Computer, 0x02 = Phone
            if (major is 0x01 or 0x02) return true;
        }

        return false;
    }
}
