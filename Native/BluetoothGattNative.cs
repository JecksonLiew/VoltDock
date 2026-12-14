using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace VoltDock.Native;

public static class BluetoothGattNative
{
    public const uint BLUETOOTH_GATT_FLAG_NONE = 0x00000000;
    public const uint BLUETOOTH_GATT_FLAG_FORCE_READ_FROM_DEVICE = 0x00000004;
    public const ushort BATTERY_SERVICE_UUID = 0x180F;
    public const ushort BATTERY_LEVEL_CHARACTERISTIC_UUID = 0x2A19;

    [StructLayout(LayoutKind.Sequential)]
    public struct BTH_LE_UUID
    {
        [MarshalAs(UnmanagedType.Bool)]
        public bool IsShortUuid;
        public BTH_LE_UUID_VALUE Value;
    }

    [StructLayout(LayoutKind.Explicit)]
    public struct BTH_LE_UUID_VALUE
    {
        [FieldOffset(0)]
        public ushort ShortUuid;
        [FieldOffset(0)]
        public Guid LongUuid;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct BTH_LE_GATT_SERVICE
    {
        public BTH_LE_UUID ServiceUuid;
        public ushort AttributeHandle;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct BTH_LE_GATT_CHARACTERISTIC
    {
        public ushort ServiceHandle;
        public BTH_LE_UUID CharacteristicUuid;
        public ushort AttributeHandle;
        public ushort CharacteristicValueHandle;
        [MarshalAs(UnmanagedType.Bool)]
        public bool IsBroadcastable;
        [MarshalAs(UnmanagedType.Bool)]
        public bool IsReadable;
        [MarshalAs(UnmanagedType.Bool)]
        public bool IsWritable;
        [MarshalAs(UnmanagedType.Bool)]
        public bool IsWritableWithoutResponse;
        [MarshalAs(UnmanagedType.Bool)]
        public bool IsSignedWritable;
        [MarshalAs(UnmanagedType.Bool)]
        public bool IsNotifiable;
        [MarshalAs(UnmanagedType.Bool)]
        public bool IsIndicatable;
        [MarshalAs(UnmanagedType.Bool)]
        public bool HasExtendedProperties;
    }

    [DllImport("BluetoothAPIs.dll", SetLastError = true)]
    public static extern int BluetoothGATTGetServices(
        SafeFileHandle hDevice,
        ushort ServicesBufferCount,
        [Out] BTH_LE_GATT_SERVICE[]? ServicesBuffer,
        out ushort ServicesBufferActual,
        uint Flags);

    [DllImport("BluetoothAPIs.dll", SetLastError = true)]
    public static extern int BluetoothGATTGetCharacteristics(
        SafeFileHandle hDevice,
        ref BTH_LE_GATT_SERVICE Service,
        ushort CharacteristicsBufferCount,
        [Out] BTH_LE_GATT_CHARACTERISTIC[]? CharacteristicsBuffer,
        out ushort CharacteristicsBufferActual,
        uint Flags);

    [DllImport("BluetoothAPIs.dll", SetLastError = true)]
    public static extern int BluetoothGATTGetCharacteristicValue(
        SafeFileHandle hDevice,
        ref BTH_LE_GATT_CHARACTERISTIC Characteristic,
        uint CharacteristicValueDataSize,
        IntPtr CharacteristicValue,
        out ushort CharacteristicValueSizeRequired,
        uint Flags);

    public static int? ReadBatteryLevelFromGattHandle(SafeFileHandle handle)
    {
        // Step 1: Enumerate GATT services on this BLE device handle
        BluetoothGATTGetServices(handle, 0, null, out ushort svcCount, BLUETOOTH_GATT_FLAG_NONE);
        if (svcCount == 0) return null;

        var services = new BTH_LE_GATT_SERVICE[svcCount];
        int hr = BluetoothGATTGetServices(handle, svcCount, services, out ushort actualSvc, BLUETOOTH_GATT_FLAG_NONE);
        if (hr != 0) return null;

        for (int i = 0; i < actualSvc; i++)
        {
            var svc = services[i];
            bool isBatterySvc = svc.ServiceUuid.IsShortUuid
                ? svc.ServiceUuid.Value.ShortUuid == BATTERY_SERVICE_UUID
                : svc.ServiceUuid.Value.LongUuid == SetupApiNative.GUID_BLE_BATTERY_SERVICE;

            if (!isBatterySvc) continue;

            BluetoothGATTGetCharacteristics(handle, ref svc, 0, null, out ushort charCount, BLUETOOTH_GATT_FLAG_NONE);
            if (charCount == 0) continue;

            var chars = new BTH_LE_GATT_CHARACTERISTIC[charCount];
            hr = BluetoothGATTGetCharacteristics(handle, ref svc, charCount, chars, out ushort actualChars, BLUETOOTH_GATT_FLAG_NONE);
            if (hr != 0) continue;

            for (int c = 0; c < actualChars; c++)
            {
                var ch = chars[c];
                bool isBatteryChar = ch.CharacteristicUuid.IsShortUuid &&
                                     ch.CharacteristicUuid.Value.ShortUuid == BATTERY_LEVEL_CHARACTERISTIC_UUID;
                if (!isBatteryChar || !ch.IsReadable) continue;

                // Try cached value first (fast and doesn't wake sleeping device), then live read if needed
                int? level = ReadCharacteristicByte(handle, ref ch, BLUETOOTH_GATT_FLAG_NONE);
                if (level.HasValue) return level;
            }
        }

        return null;
    }

    private static int? ReadCharacteristicByte(SafeFileHandle handle, ref BTH_LE_GATT_CHARACTERISTIC ch, uint flags)
    {
        BluetoothGATTGetCharacteristicValue(handle, ref ch, 0, IntPtr.Zero, out ushort reqSize, flags);
        if (reqSize < 5) return null; // 4-byte DataSize + at least 1 byte data

        IntPtr buf = Marshal.AllocHGlobal(reqSize);
        try
        {
            int hr = BluetoothGATTGetCharacteristicValue(handle, ref ch, reqSize, buf, out _, flags);
            if (hr != 0) return null;

            uint dataSize = (uint)Marshal.ReadInt32(buf, 0);
            if (dataSize >= 1)
            {
                byte value = Marshal.ReadByte(buf, 4);
                if (value <= 100) return value;
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buf);
        }

        return null;
    }
}
