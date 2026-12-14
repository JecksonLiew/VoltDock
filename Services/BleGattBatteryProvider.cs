using System.Runtime.InteropServices;
using VoltDock.Models;
using VoltDock.Native;
using static VoltDock.Native.HidNative;
using static VoltDock.Native.SetupApiNative;

namespace VoltDock.Services;

/// <summary>
/// Directly reads the Bluetooth LE GATT Battery Service (UUID 0x180F, Characteristic 0x2A19)
/// for connected BLE mice, keyboards, headsets, and controllers.
/// </summary>
public class BleGattBatteryProvider : IBatteryProvider
{
    public string ProviderName => "BLE GATT (0x180F)";

    public IReadOnlyList<BatteryReading> QueryDevices(List<string> diagnostics)
    {
        var results = new List<BatteryReading>();

        try
        {
            var interfaces = EnumerateDeviceInterfaces(GUID_BLUETOOTHLE_DEVICE_INTERFACE);
            if (interfaces.Count == 0) return results;

            // Open a devinfo list for reading properties of BLE device interfaces
            Guid bleGuid = GUID_BLUETOOTHLE_DEVICE_INTERFACE;
            IntPtr hDevInfo = SetupDiGetClassDevs(ref bleGuid, null, IntPtr.Zero, DIGCF_PRESENT | DIGCF_DEVICEINTERFACE);
            if (hDevInfo == IntPtr.Zero || hDevInfo == new IntPtr(-1))
                return results;

            try
            {
                uint idx = 0;
                while (true)
                {
                    var ifData = new SP_DEVICE_INTERFACE_DATA
                    {
                        cbSize = (uint)Marshal.SizeOf<SP_DEVICE_INTERFACE_DATA>()
                    };
                    if (!SetupDiEnumDeviceInterfaces(hDevInfo, IntPtr.Zero, ref bleGuid, idx, ref ifData))
                        break;
                    idx++;

                    var devInfo = new SP_DEVINFO_DATA { cbSize = (uint)Marshal.SizeOf<SP_DEVINFO_DATA>() };
                    SetupDiGetDeviceInterfaceDetail(hDevInfo, ref ifData, IntPtr.Zero, 0, out uint reqSize, ref devInfo);
                    if (reqSize == 0) continue;

                    string? devicePath = null;
                    IntPtr detailBuf = Marshal.AllocHGlobal((int)reqSize);
                    try
                    {
                        Marshal.WriteInt32(detailBuf, IntPtr.Size == 8 ? 8 : 6);
                        if (SetupDiGetDeviceInterfaceDetail(hDevInfo, ref ifData, detailBuf, reqSize, out _, ref devInfo))
                            devicePath = Marshal.PtrToStringUni(IntPtr.Add(detailBuf, 4));
                    }
                    finally
                    {
                        Marshal.FreeHGlobal(detailBuf);
                    }

                    if (string.IsNullOrEmpty(devicePath)) continue;

                    // Only query connected BLE devices
                    bool? isConnected = GetDevicePropertyBool(hDevInfo, ref devInfo, DEVPKEY_Aep_IsConnected);
                    if (isConnected == false) continue;

                    using var handle = CreateFile(
                        devicePath,
                        GENERIC_READ,
                        FILE_SHARE_READ | FILE_SHARE_WRITE,
                        IntPtr.Zero,
                        OPEN_EXISTING,
                        0,
                        IntPtr.Zero);

                    if (handle.IsInvalid) continue;

                    int? level = BluetoothGattNative.ReadBatteryLevelFromGattHandle(handle);
                    if (!level.HasValue) continue;

                    string rawName = GetDevicePropertyString(hDevInfo, ref devInfo, DEVPKEY_Device_FriendlyName)
                                     ?? GetDevicePropertyString(hDevInfo, ref devInfo, DEVPKEY_Device_DeviceDesc)
                                     ?? "BLE 无线设备";
                    string cleanName = DeviceClassifier.CleanDeviceName(rawName);
                    string vendor = DeviceClassifier.InferVendor(cleanName,
                        GetDevicePropertyString(hDevInfo, ref devInfo, DEVPKEY_Device_Manufacturer) ?? "");
                    Guid? containerId = GetDevicePropertyGuid(hDevInfo, ref devInfo, DEVPKEY_Device_ContainerId);
                    string? btAddr = GetDevicePropertyString(hDevInfo, ref devInfo, DEVPKEY_Bluetooth_DeviceAddress);

                    string id = !string.IsNullOrEmpty(btAddr)
                        ? $"bt_{btAddr}"
                        : containerId.HasValue ? $"ble_{containerId.Value:N}" : $"ble_{DeviceClassifier.NormalizeKey(cleanName)}";

                    results.Add(new BatteryReading(
                        Id: id,
                        Name: cleanName,
                        Vendor: vendor,
                        Category: DeviceClassifier.Classify(cleanName, vendor),
                        Protocol: ConnectionProtocol.BluetoothLE,
                        BatteryPercent: level.Value,
                        IsCharging: false,
                        IsConnected: true,
                        ProviderSource: ProviderName,
                        IsExactPercent: true,
                        ContainerKey: containerId?.ToString("N")
                    ));

                    diagnostics.Add($"[BLE GATT] {cleanName} -> {level.Value}%");
                }
            }
            finally
            {
                SetupDiDestroyDeviceInfoList(hDevInfo);
            }
        }
        catch (Exception ex)
        {
            diagnostics.Add($"[BLE GATT] Error: {ex.Message}");
        }

        return results;
    }
}
