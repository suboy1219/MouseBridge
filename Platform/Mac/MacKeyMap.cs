using static MouseBridge.Platform.Windows.Win32;

namespace MouseBridge.Platform.Mac;

public enum MacModifier
{
    None,
    Shift,
    Control,
    Option,
    Command,
    CapsLock
}

public static class MacKeyMap
{
    private static readonly Dictionary<ushort, ushort> Keys = BuildKeys();

    public static bool TryMapWindowsVk(
        ushort vk,
        ushort scan,
        bool extended,
        bool ctrlAsCommand,
        out ushort macKey,
        out MacModifier modifier)
    {
        modifier = MacModifier.None;

        switch (vk)
        {
            case VK_CAPITAL:
                macKey = 57;
                modifier = MacModifier.CapsLock;
                return true;
            case VK_SHIFT:
            case VK_LSHIFT:
            case VK_RSHIFT:
                macKey = vk == VK_RSHIFT || scan == 0x36 ? (ushort)60 : (ushort)56;
                modifier = MacModifier.Shift;
                return true;
            case VK_CONTROL:
            case VK_LCONTROL:
            case VK_RCONTROL:
            {
                var right = vk == VK_RCONTROL || (vk == VK_CONTROL && extended);
                macKey = ctrlAsCommand
                    ? right ? (ushort)54 : (ushort)55
                    : right ? (ushort)62 : (ushort)59;
                modifier = ctrlAsCommand ? MacModifier.Command : MacModifier.Control;
                return true;
            }
            case VK_MENU:
            case VK_LMENU:
            case VK_RMENU:
            {
                var right = vk == VK_RMENU || (vk == VK_MENU && extended);
                macKey = right ? (ushort)61 : (ushort)58;
                modifier = MacModifier.Option;
                return true;
            }
            case VK_LWIN:
            case VK_RWIN:
            {
                var right = vk == VK_RWIN;
                macKey = ctrlAsCommand
                    ? right ? (ushort)62 : (ushort)59
                    : right ? (ushort)54 : (ushort)55;
                modifier = ctrlAsCommand ? MacModifier.Control : MacModifier.Command;
                return true;
            }
        }

        if (Keys.TryGetValue(vk, out macKey))
        {
            return true;
        }

        macKey = 0;
        return false;
    }

    public static ulong FlagFor(MacModifier modifier) => modifier switch
    {
        MacModifier.Shift => MacNative.kCGEventFlagMaskShift,
        MacModifier.Control => MacNative.kCGEventFlagMaskControl,
        MacModifier.Option => MacNative.kCGEventFlagMaskAlternate,
        MacModifier.Command => MacNative.kCGEventFlagMaskCommand,
        MacModifier.CapsLock => MacNative.kCGEventFlagMaskAlphaShift,
        _ => 0
    };

    private static Dictionary<ushort, ushort> BuildKeys()
    {
        var keys = new Dictionary<ushort, ushort>
        {
            [VK_BACK] = 51,
            [VK_TAB] = 48,
            [VK_RETURN] = 36,
            [VK_CAPITAL] = 57,
            [VK_ESCAPE] = 53,
            [VK_SPACE] = 49,
            [VK_PRIOR] = 116,
            [VK_NEXT] = 121,
            [VK_END] = 119,
            [VK_HOME] = 115,
            [VK_LEFT] = 123,
            [VK_UP] = 126,
            [VK_RIGHT] = 124,
            [VK_DOWN] = 125,
            [VK_INSERT] = 114,
            [VK_DELETE] = 117,
            [VK_OEM_1] = 41,
            [VK_OEM_PLUS] = 24,
            [VK_OEM_COMMA] = 43,
            [VK_OEM_MINUS] = 27,
            [VK_OEM_PERIOD] = 47,
            [VK_OEM_2] = 44,
            [VK_OEM_3] = 50,
            [VK_OEM_4] = 33,
            [VK_OEM_5] = 42,
            [VK_OEM_6] = 30,
            [VK_OEM_7] = 39
        };

        ushort[] letters =
        [
            0, 11, 8, 2, 14, 3, 5, 4, 34, 38, 40, 37,
            46, 45, 31, 35, 12, 15, 1, 17, 32, 9, 13, 7, 16, 6
        ];
        for (ushort i = 0; i < letters.Length; i++)
        {
            keys[(ushort)(0x41 + i)] = letters[i];
        }

        ushort[] digits = [29, 18, 19, 20, 21, 23, 22, 26, 28, 25];
        for (ushort i = 0; i < digits.Length; i++)
        {
            keys[(ushort)(0x30 + i)] = digits[i];
        }

        ushort[] functionKeys = [122, 120, 99, 118, 96, 97, 98, 100, 101, 109, 103, 111];
        for (ushort i = 0; i < functionKeys.Length; i++)
        {
            keys[(ushort)(VK_F1 + i)] = functionKeys[i];
        }

        ushort[] numpad =
        [
            82, 83, 84, 85, 86, 87, 88, 89, 91, 92
        ];
        for (ushort i = 0; i < numpad.Length; i++)
        {
            keys[(ushort)(0x60 + i)] = numpad[i];
        }
        keys[0x6A] = 67;
        keys[0x6B] = 69;
        keys[0x6D] = 78;
        keys[0x6E] = 65;
        keys[0x6F] = 75;

        return keys;
    }
}
