using System.Runtime.InteropServices;
using System.Text;

namespace VoltDock.Native;

public static class SetupApiNative
{
    public const uint DIGCF_DEFAULT = 0x00000001;
    public const uint DIGCF_PRESENT = 0x00000002;
    public const uint DIGCF_ALLCLASSES = 0x00000004;
    public const uint DIGCF_PROFILE = 0x00000008;
    public const uint DIGCF_DEVICEINTERFACE = 0x00000010;

    public const uint DEVPROP_TYPE_BYTE = 0x00000003;
    public const uint DEVPROP_TYPE_UINT32 = 0x00000007;
    public const uint DEVPROP_TYPE_INT32 = 0x00000006;
    public const uint DEVPROP_TYPE_GUID = 0x0000000D;
    public const uint DEVPROP_TYPE_BOOLEAN = 0x00000011;
    public const uint DEVPROP_TYPE_STRING = 0x00000012;

    public static readonly Guid GUID_DEVCLASS_BLUETOOTH = new("e0cbf06c-cd8b-4647-bb8a-263b43f0f974");
    public static readonly Guid GUID_DEVINTERFACE_HID = new("4D1E55B2-F16F-11CF-88CB-001111000030");
    public static readonly Guid GUID_BLUETOOTHLE_DEVICE_INTERFACE = new("781aee18-7733-4ce4-add0-91f41c67b592");
    public static readonly Guid GUID_BLE_BATTERY_SERVICE = new("0000180F-0000-1000-8000-00805F9B34FB");

    // Standard Windows DEVPKEYs
    public static readonly DEVPROPKEY DEVPKEY_Device_DeviceDesc =
        new(new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), 2);
    public static readonly DEVPROPKEY DEVPKEY_Device_ClassGuid =
        new(new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), 10);
    public static readonly DEVPROPKEY DEVPKEY_Device_Manufacturer =
        new(new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), 13);
    public static readonly DEVPROPKEY DEVPKEY_Device_FriendlyName =
        new(new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), 14);
    public static readonly DEVPROPKEY DEVPKEY_Device_ContainerId =
        new(new Guid("8c7ed206-3f8a-4827-b3ab-ae9e1faefc6c"), 2);
    public static readonly DEVPROPKEY DEVPKEY_Device_InstanceId =
        new(new Guid("78c34fc8-104a-4aca-9ea4-524d52996e57"), 256);

    // Connection state
    public static readonly DEVPROPKEY DEVPKEY_Aep_IsConnected =
        new(new Guid("83DA6326-97A6-4088-9453-A1923F573B29"), 15);

    // Bluetooth Hands-Free / Classic / BLE Battery Level (0-100, BYTE)
    public static readonly DEVPROPKEY DEVPKEY_Bluetooth_BatteryLevel =
        new(new Guid("104EA319-6EE2-4701-BD47-8DDBF425BBE5"), 2);

    // Bluetooth Class of Device (UINT32) & Device Address (STRING)
    public static readonly DEVPROPKEY DEVPKEY_Bluetooth_DeviceAddress =
        new(new Guid("2BD67D8B-8BEB-48D5-87E0-6CDA3428040A"), 1);
    public static readonly DEVPROPKEY DEVPKEY_Bluetooth_ClassOfDevice =
        new(new Guid("2BD67D8B-8BEB-48D5-87E0-6CDA3428040A"), 10);

    // Windows 11 22H2+ native wireless battery properties (HID / BT / Audio)
    public static readonly DEVPROPKEY DEVPKEY_Device_BatteryPlusCharging =
        new(new Guid("49CD1F76-5626-4B17-A4E8-18B4AA1A2213"), 10);
    public static readonly DEVPROPKEY DEVPKEY_Device_BatteryPlusChargingText =
        new(new Guid("49CD1F76-5626-4B17-A4E8-18B4AA1A2213"), 23);
    public static readonly DEVPROPKEY DEVPKEY_Bluetooth_BatteryAlt =
        new(new Guid("49CD1F76-5626-4B17-A4E8-18B4AA1A2213"), 2);

    [StructLayout(LayoutKind.Sequential)]
    public struct DEVPROPKEY
    {
        public Guid fmtid;
        public uint pid;

        public DEVPROPKEY(Guid guid, uint pid)
        {
            fmtid = guid;
            this.pid = pid;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct SP_DEVINFO_DATA
    {
        public uint cbSize;
        public Guid ClassGuid;
        public uint DevInst;
        public IntPtr Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct SP_DEVICE_INTERFACE_DATA
    {
        public uint cbSize;
        public Guid InterfaceClassGuid;
        public uint Flags;
        public IntPtr Reserved;
    }

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern IntPtr SetupDiGetClassDevs(
        IntPtr ClassGuid,
        string? Enumerator,
        IntPtr hwndParent,
        uint Flags);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern IntPtr SetupDiGetClassDevs(
        ref Guid ClassGuid,
        string? Enumerator,
        IntPtr hwndParent,
        uint Flags);

    [DllImport("setupapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SetupDiEnumDeviceInfo(
        IntPtr DeviceInfoSet,
        uint MemberIndex,
        ref SP_DEVINFO_DATA DeviceInfoData);

    [DllImport("setupapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SetupDiEnumDeviceInterfaces(
        IntPtr DeviceInfoSet,
        IntPtr DeviceInfoData,
        ref Guid InterfaceClassGuid,
        uint MemberIndex,
        ref SP_DEVICE_INTERFACE_DATA DeviceInterfaceData);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SetupDiGetDeviceInterfaceDetail(
        IntPtr DeviceInfoSet,
        ref SP_DEVICE_INTERFACE_DATA DeviceInterfaceData,
        IntPtr DeviceInterfaceDetailData,
        uint DeviceInterfaceDetailDataSize,
        out uint RequiredSize,
        ref SP_DEVINFO_DATA DeviceInfoData);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SetupDiGetDevicePropertyW(
        IntPtr DeviceInfoSet,
        ref SP_DEVINFO_DATA DeviceInfoData,
        ref DEVPROPKEY PropertyKey,
        out uint PropertyType,
        byte[]? PropertyBuffer,
        uint PropertyBufferSize,
        out uint RequiredSize,
        uint Flags);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SetupDiGetDeviceInstanceIdW(
        IntPtr DeviceInfoSet,
        ref SP_DEVINFO_DATA DeviceInfoData,
        StringBuilder DeviceInstanceId,
        uint DeviceInstanceIdSize,
        out uint RequiredSize);

    [DllImport("setupapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SetupDiDestroyDeviceInfoList(IntPtr DeviceInfoSet);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    public static extern uint CM_Get_DevNode_Status(
        out uint pulStatus,
        out uint pulProblemNumber,
        uint dnDevInst,
        uint ulFlags);

    public const uint DN_STARTED = 0x00000008;

    public static string? GetDevicePropertyString(IntPtr hDevInfo, ref SP_DEVINFO_DATA devInfo, DEVPROPKEY key)
    {
        SetupDiGetDevicePropertyW(hDevInfo, ref devInfo, ref key, out uint propType, null, 0, out uint required, 0);
        if (required == 0) return null;

        byte[] buffer = new byte[required];
        if (!SetupDiGetDevicePropertyW(hDevInfo, ref devInfo, ref key, out propType, buffer, required, out _, 0))
            return null;

        if (propType == DEVPROP_TYPE_STRING)
            return Encoding.Unicode.GetString(buffer).TrimEnd('\0');

        return null;
    }

    public static Guid? GetDevicePropertyGuid(IntPtr hDevInfo, ref SP_DEVINFO_DATA devInfo, DEVPROPKEY key)
    {
        byte[] buffer = new byte[16];
        if (!SetupDiGetDevicePropertyW(hDevInfo, ref devInfo, ref key, out uint propType, buffer, 16, out uint required, 0))
            return null;

        if (propType == DEVPROP_TYPE_GUID && required >= 16)
            return new Guid(buffer);

        return null;
    }

    public static byte? GetDevicePropertyByte(IntPtr hDevInfo, ref SP_DEVINFO_DATA devInfo, DEVPROPKEY key)
    {
        byte[] buffer = new byte[4];
        if (!SetupDiGetDevicePropertyW(hDevInfo, ref devInfo, ref key, out uint propType, buffer, (uint)buffer.Length, out uint required, 0))
            return null;

        if (required >= 1 && (propType == DEVPROP_TYPE_BYTE || propType == DEVPROP_TYPE_UINT32 || propType == DEVPROP_TYPE_INT32))
            return buffer[0];

        return null;
    }

    public static uint? GetDevicePropertyUInt32(IntPtr hDevInfo, ref SP_DEVINFO_DATA devInfo, DEVPROPKEY key)
    {
        byte[] buffer = new byte[4];
        if (!SetupDiGetDevicePropertyW(hDevInfo, ref devInfo, ref key, out uint propType, buffer, 4, out uint required, 0))
            return null;

        if (required >= 4 && (propType == DEVPROP_TYPE_UINT32 || propType == DEVPROP_TYPE_INT32))
            return BitConverter.ToUInt32(buffer, 0);

        return null;
    }

    public static bool? GetDevicePropertyBool(IntPtr hDevInfo, ref SP_DEVINFO_DATA devInfo, DEVPROPKEY key)
    {
        byte[] buffer = new byte[4];
        if (!SetupDiGetDevicePropertyW(hDevInfo, ref devInfo, ref key, out uint propType, buffer, 4, out uint required, 0))
            return null;

        if (required >= 1 && propType == DEVPROP_TYPE_BOOLEAN)
            return buffer[0] != 0;

        return null;
    }

    public static List<(string DevicePath, SP_DEVINFO_DATA DevInfo)> EnumerateDeviceInterfaces(Guid interfaceGuid)
    {
        var results = new List<(string, SP_DEVINFO_DATA)>();
        Guid guid = interfaceGuid;
        IntPtr hDevInfo = SetupDiGetClassDevs(ref guid, null, IntPtr.Zero, DIGCF_PRESENT | DIGCF_DEVICEINTERFACE);
        if (hDevInfo == IntPtr.Zero || hDevInfo == new IntPtr(-1))
            return results;

        try
        {
            uint index = 0;
            while (true)
            {
                var ifData = new SP_DEVICE_INTERFACE_DATA
                {
                    cbSize = (uint)Marshal.SizeOf<SP_DEVICE_INTERFACE_DATA>()
                };

                if (!SetupDiEnumDeviceInterfaces(hDevInfo, IntPtr.Zero, ref guid, index, ref ifData))
                    break;
                index++;

                var devInfo = new SP_DEVINFO_DATA
                {
                    cbSize = (uint)Marshal.SizeOf<SP_DEVINFO_DATA>()
                };

                SetupDiGetDeviceInterfaceDetail(hDevInfo, ref ifData, IntPtr.Zero, 0, out uint requiredSize, ref devInfo);
                if (requiredSize == 0) continue;

                IntPtr detailBuffer = Marshal.AllocHGlobal((int)requiredSize);
                try
                {
                    // cbSize of SP_DEVICE_INTERFACE_DETAIL_DATA_W is 8 on 64-bit, 6 on 32-bit
                    Marshal.WriteInt32(detailBuffer, IntPtr.Size == 8 ? 8 : 6);
                    if (SetupDiGetDeviceInterfaceDetail(hDevInfo, ref ifData, detailBuffer, requiredSize, out _, ref devInfo))
                    {
                        string? path = Marshal.PtrToStringUni(IntPtr.Add(detailBuffer, 4));
                        if (!string.IsNullOrEmpty(path))
                            results.Add((path, devInfo));
                    }
                }
                finally
                {
                    Marshal.FreeHGlobal(detailBuffer);
                }
            }
        }
        finally
        {
            SetupDiDestroyDeviceInfoList(hDevInfo);
        }

        return results;
    }
}
