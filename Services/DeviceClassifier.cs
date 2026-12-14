using VoltDock.Models;

namespace VoltDock.Services;

public static class DeviceClassifier
{
    private static readonly string[] GenericJunkNames =
    {
        "microsoft bluetooth enumerator",
        "microsoft bluetooth le enumerator",
        "bluetooth device (rfcomm protocol tdi)",
        "bluetooth device (personal area network)",
        "bluetooth hands-free",
        "bluetooth avrcp",
        "hid-compliant",
        "usb input device",
        "generic bluetooth",
        "intel(r) wireless bluetooth",
        "realtek bluetooth",
        "mediatek bluetooth",
        "qualcomm bluetooth",
        "hands-free ag audio",
        "stereo",
        "avrcp transport",
        "device information service",
        "battery service",
        "generic access",
        "generic attribute"
    };

    public static bool IsGenericSubNodeName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return true;
        string lower = name.Trim().ToLowerInvariant();
        if (lower.Length <= 2) return true;
        foreach (string junk in GenericJunkNames)
        {
            if (lower.Contains(junk)) return true;
        }
        return false;
    }

    public static string CleanDeviceName(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "无线设备";
        string cleaned = name.Trim();

        // Remove Windows audio/BT suffixes like " Hands-Free AG Audio", " Stereo", " Avrcp Transport"
        string[] suffixes =
        {
            " Hands-Free AG Audio",
            " Hands-Free",
            " Stereo",
            " Avrcp Transport",
            " AVRCP Transport",
            " LE",
            " (Bluetooth)"
        };

        foreach (string suffix in suffixes)
        {
            if (cleaned.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) && cleaned.Length > suffix.Length + 2)
            {
                cleaned = cleaned[..^suffix.Length].Trim();
            }
        }

        return cleaned;
    }

    public static DeviceCategory Classify(string name, string vendor = "", uint? bluetoothClassOfDevice = null)
    {
        string text = $"{vendor} {name}".ToLowerInvariant();

        // 1. High-confidence keyword matching first (most accurate for gaming peripherals)
        if (ContainsAny(text, "mouse", "viper", "deathadder", "basilisk", "naga", "cobra", "superlight",
                "dex", "mx master", "mx anywhere", "mx vertical", "g502", "g304", "g305", "g309", "g703", "g903",
                "g pro wireless", "pro x superlight", "aerox", "harpe", "keris", "gladius", "lamzu", "pulsar",
                "finalmouse", "wlmouse", "sora", "dav3", "鼠标"))
            return DeviceCategory.Mouse;

        if (ContainsAny(text, "xbox", "controller", "gamepad", "dualsense", "dualshock", "wireless controller",
                "8bitdo", "switch pro", "joy-con", "flydigi", "apex 4", "vader", "wolverine", "手柄"))
            return DeviceCategory.Gamepad;

        if (ContainsAny(text, "airpods", "earbuds", "buds", "wf-", "freebuds", "bose quietcomfort ultra earbuds",
                "beats fit", "beats studio buds", "momentum true wireless", "linkbuds", "pods"))
            return DeviceCategory.Earbuds;

        if (ContainsAny(text, "headset", "headphone", "wh-", "blackshark", "barracuda", "kraken", "pro x 2",
                "g733", "g735", "g535", "g435", "arctis", "cloud", "hs80", "virtuoso", "qc35", "qc45",
                "quietcomfort", "momentum", "studio3", "studio pro", "xm4", "xm5", "xm6", "maxwell",
                "astro", "a50", "耳机", "earphone", "audio"))
            return DeviceCategory.Headset;

        if (ContainsAny(text, "keyboard", "keychron", "g915", "g715", "mx keys", "mx mechanical",
                "blackwidow", "huntsman", "deathstalker", "k65", "k70", "nuphy", "wooting", "hhkb", "键盘"))
            return DeviceCategory.Keyboard;

        if (ContainsAny(text, "speaker", "soundbar", "homepod", "jbl flip", "jbl charge", "marshall",
                "soundlink", "bose flex", "音箱", "音响"))
            return DeviceCategory.Speaker;

        // 2. Fallback to Bluetooth Class of Device (CoD) bitfield
        if (bluetoothClassOfDevice.HasValue && bluetoothClassOfDevice.Value != 0)
        {
            uint cod = bluetoothClassOfDevice.Value;
            uint major = (cod >> 8) & 0x1F;
            uint minor = (cod >> 2) & 0x3F;

            if (major == 0x04) // Audio/Video
            {
                return minor switch
                {
                    0x01 or 0x02 or 0x06 => DeviceCategory.Headset, // Wearable headset, Hands-free, Headphones
                    0x05 or 0x08 => DeviceCategory.Speaker,         // Loudspeaker, Car audio
                    _ => DeviceCategory.Headset
                };
            }
            if (major == 0x05) // Peripheral
            {
                uint peripheralTop = (minor >> 4) & 0x03;
                uint peripheralLow = minor & 0x0F;
                if (peripheralLow is 0x01 or 0x02) return DeviceCategory.Gamepad; // Joystick / Gamepad
                if (peripheralTop == 0x02) return DeviceCategory.Mouse;           // Pointing device
                if (peripheralTop == 0x01) return DeviceCategory.Keyboard;        // Keyboard
            }
        }

        return DeviceCategory.BluetoothOther;
    }

    public static string InferVendor(string name, string existingVendor = "")
    {
        if (!string.IsNullOrWhiteSpace(existingVendor) &&
            !existingVendor.Equals("Microsoft", StringComparison.OrdinalIgnoreCase) &&
            !existingVendor.Equals("(Standard system devices)", StringComparison.OrdinalIgnoreCase))
        {
            return existingVendor;
        }

        string lower = name.ToLowerInvariant();
        if (ContainsAny(lower, "logitech", "pro x 2", "superlight", "mx master", "mx keys", "g502", "g915", "g733", "g304", "g305", "dex"))
            return "Logitech";
        if (ContainsAny(lower, "razer", "viper", "deathadder", "basilisk", "blackshark", "barracuda", "kraken", "blackwidow", "huntsman", "cobra", "naga"))
            return "Razer";
        if (ContainsAny(lower, "xbox"))
            return "Microsoft";
        if (ContainsAny(lower, "dualsense", "dualshock", "wh-", "wf-", "sony"))
            return "Sony";
        if (ContainsAny(lower, "airpods", "apple", "magic mouse", "magic keyboard", "beats"))
            return "Apple";
        if (ContainsAny(lower, "steelseries", "arctis", "aerox"))
            return "SteelSeries";
        if (ContainsAny(lower, "corsair", "hs80", "virtuoso"))
            return "Corsair";
        if (ContainsAny(lower, "bose", "quietcomfort", "soundlink"))
            return "Bose";
        if (ContainsAny(lower, "sennheiser", "momentum"))
            return "Sennheiser";
        if (ContainsAny(lower, "hyperx", "cloud"))
            return "HyperX";
        if (ContainsAny(lower, "asus", "rog", "harpe", "keris"))
            return "ASUS ROG";

        return existingVendor;
    }

    public static string NormalizeKey(string name)
    {
        var chars = name.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray();
        return new string(chars);
    }

    private static bool ContainsAny(string text, params string[] terms)
    {
        foreach (string term in terms)
        {
            if (text.Contains(term, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }
}
