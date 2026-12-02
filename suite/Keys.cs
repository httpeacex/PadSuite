namespace PadSuite;

/// <summary>Gamepad controls, shared by both mappings.</summary>
public enum Gp
{
    A, B, X, Y, LB, RB, LS, RS, Start, Back, Guide,
    DpadUp, DpadDown, DpadLeft, DpadRight,
    LT, RT,
    LUp, LDown, LLeft, LRight,
    RUp, RDown, RLeft, RRight
}

/// <summary>What a gamepad control emits (gamepad -> keys).</summary>
public enum Act { None, Key, MouseBtn }

/// <summary>Input-source sentinels. >= 0x1001 is a mouse button.</summary>
public static class Src
{
    public const int None = 0;
    public const int MouseL = 0x1001;
    public const int MouseR = 0x1002;
    public const int MouseM = 0x1003;
    public const int MouseX1 = 0x1004;
    public const int MouseX2 = 0x1005;

    public static bool IsMouse(int s) => s >= MouseL && s <= MouseX2;
    public static int MouseIndex(int s) => s - MouseL;
}

public static class KeyNames
{
    public static string Describe(int src)
    {
        if (src == Src.None || src == 0) return "-";
        if (Src.IsMouse(src))
            return Src.MouseIndex(src) switch { 0 => "ЛКМ", 1 => "ПКМ", 2 => "Колесо (клик)", 3 => "Мышь X1", _ => "Мышь X2" };
        return DescribeVk(src);
    }

    public static string DescribeVk(int vk) => vk switch
    {
        0x20 => "Space", 0x0D => "Enter", 0x1B => "Esc", 0x09 => "Tab", 0x08 => "Backspace",
        0x2D => "Insert", 0x2E => "Delete", 0x24 => "Home", 0x23 => "End",
        0x21 => "PageUp", 0x22 => "PageDown", 0x14 => "CapsLock",
        0xBD => "-", 0xBB => "=", 0xBC => ",", 0xBE => ".", 0xBF => "/",
        0xBA => ";", 0xC0 => "~", 0xDB => "[", 0xDD => "]", 0xDC => "\\", 0xDE => "'",
        >= 0x41 and <= 0x5A => ((char)vk).ToString(),
        >= 0x30 and <= 0x39 => ((char)vk).ToString(),
        >= 0x60 and <= 0x69 => "Num" + (vk - 0x60),
        >= 0x70 and <= 0x87 => "F" + (vk - 0x70 + 1),
        0x25 => "Left", 0x26 => "Up", 0x27 => "Right", 0x28 => "Down",
        0xA0 => "LShift", 0xA1 => "RShift", 0xA2 => "LCtrl", 0xA3 => "RCtrl", 0xA4 => "LAlt", 0xA5 => "RAlt",
        0x10 => "Shift", 0x11 => "Ctrl", 0x12 => "Alt",
        _ => "0x" + vk.ToString("X2")
    };
}
